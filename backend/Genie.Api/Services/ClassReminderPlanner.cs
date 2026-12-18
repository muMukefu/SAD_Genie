using Genie.Api.Data;
using Genie.Api.Common;
using Genie.Api.DTOs.Reminders;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Ics;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public sealed class ClassReminderPlanner(GenieDbContext db, TimeProvider? clock = null)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private DateTimeOffset Now => (clock ?? TimeProvider.System).GetUtcNow();

    public async Task SyncAsync(Guid userId, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try { await SyncCoreAsync(userId, ct); }
        finally { Gate.Release(); }
    }

    private async Task SyncCoreAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.SingleOrDefaultAsync(item => item.Id == userId, ct);
        if (user is null) return;
        var existing = await db.ClassReminderDeliveries.IgnoreQueryFilters().Include(d => d.Schedule).ThenInclude(s => s.Enrollment).Where(item => item.UserId == userId).ToListAsync(ct);
        var expected = new HashSet<(Guid, DateTimeOffset, ReminderChannel)>();
        var now = Now;
        var termCalendars = await db.TermCalendars.AsNoTracking()
            .Where(c => c.UserId == userId && c.AcademicYear == user.ReminderAcademicYear
                && c.FirstWeekMonday != default).ToListAsync(ct);
        var matchingCalendars = termCalendars
            .Where(c => SemesterNormalizer.Same(c.Semester, user.ReminderSemester)).ToList();
        var distinctMondays = matchingCalendars.Select(c => c.FirstWeekMonday).Distinct().ToList();
        DateOnly? firstMonday = distinctMondays.Count == 1 ? distinctMondays[0]
            : matchingCalendars.Count == 0 ? user.FirstWeekMonday : null;
        if (user.ClassRemindersEnabled && firstMonday is { } monday && monday != default
            && ReminderPolicy.IsEnabled(user, user.ClassReminderChannel))
        {
            var schedules = await db.CourseSchedules.AsNoTracking()
                .Include(s => s.Enrollment).ThenInclude(e => e.CourseOffering)
                .Where(schedule => schedule.Enrollment.UserId == userId && schedule.Enrollment.IsConfirmed
                    && schedule.Enrollment.Status == EnrollmentStatus.Active
                    && schedule.Enrollment.CourseOffering.AcademicYear == user.ReminderAcademicYear)
                .ToListAsync(ct);
            schedules = schedules.Where(schedule =>
                SemesterNormalizer.Same(schedule.Enrollment.CourseOffering.Semester, user.ReminderSemester)).ToList();
            var offset = TimeSpan.FromMinutes(user.TimezoneOffsetMinutes);
            var today = DateOnly.FromDateTime(now.ToOffset(offset).DateTime);
            foreach (var schedule in schedules)
            {
                var period = TongjiPeriodTable.Periods.FirstOrDefault(item => item.No == schedule.StartPeriod);
                if (period is null) continue;
                for (var day = 0; day <= 14; day++)
                {
                    var date = today.AddDays(day);
                    if (date.DayNumber < monday.DayNumber) continue;
                    var week = (date.DayNumber - monday.DayNumber) / 7 + 1;
                    if (((int)date.DayOfWeek + 6) % 7 + 1 != schedule.DayOfWeek || !CourseService.IsActiveInWeek(schedule, week)) continue;
                    var start = new DateTimeOffset(date.ToDateTime(period.Start), offset);
                    var planned = ReminderPolicy.ApplyQuietHours(user, start.AddMinutes(-user.ClassReminderOffsetMinutes));
                    if (planned > start) continue;
                    if (existing.Any(d => d.Status == ReminderDeliveryStatus.Triggered &&
                        d.Schedule.EnrollmentId == schedule.EnrollmentId && d.ClassStartTime == start &&
                        d.Channel == user.ClassReminderChannel)) continue;
                    var key = (schedule.Id, start, user.ClassReminderChannel);
                    var row = existing.FirstOrDefault(item => (item.ScheduleId, item.ClassStartTime, item.Channel) == key);
                    if (start <= now)
                    {
                        // Allow acknowledgement of an already-issued reminder despite network/polling latency.
                        if (row is not null && now - start <= TimeSpan.FromMinutes(15)) expected.Add(key);
                        continue;
                    }
                    expected.Add(key);
                    if (row is null)
                    {
                        row = new ClassReminderDelivery { ScheduleId = schedule.Id, UserId = userId,
                            ClassStartTime = start, Channel = user.ClassReminderChannel, PlannedTime = planned,
                            ScheduledTime = planned < now ? now : planned };
                        db.ClassReminderDeliveries.Add(row);
                    }
                    else if (row.Status == ReminderDeliveryStatus.Cancelled ||
                        ((row.Status is ReminderDeliveryStatus.Pending or ReminderDeliveryStatus.Scheduled) && row.PlannedTime != planned))
                    {
                        row.PlannedTime = planned;
                        row.ScheduledTime = planned < now ? now : planned;
                        row.Status = ReminderDeliveryStatus.Pending;
                    }
                }
            }
        }
        foreach (var row in existing.Where(item => item.Status is ReminderDeliveryStatus.Pending or ReminderDeliveryStatus.Scheduled))
            if (!expected.Contains((row.ScheduleId, row.ClassStartTime, row.Channel))) row.Status = ReminderDeliveryStatus.Cancelled;
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ReminderDeliveryResponse>> ListAsync(Guid userId, bool history, CancellationToken ct)
    {
        var rows = await db.ClassReminderDeliveries.IgnoreQueryFilters().AsNoTracking().Include(item => item.Schedule).ThenInclude(s => s.Enrollment).ThenInclude(e => e.CourseOffering)
            .Where(item => item.UserId == userId && item.Schedule.Enrollment.UserId == userId && (history
                ? item.Status == ReminderDeliveryStatus.Triggered || item.Status == ReminderDeliveryStatus.Failed
                : item.Status == ReminderDeliveryStatus.Pending || item.Status == ReminderDeliveryStatus.Scheduled)).ToListAsync(ct);
        return rows.Select(item => new ReminderDeliveryResponse(item.Id, item.ScheduleId,
            $"{item.Schedule.Enrollment.DisplayName ?? item.Schedule.Enrollment.CourseOffering.Name} · 第{item.Schedule.StartPeriod}–{item.Schedule.EndPeriod}节 · {item.Schedule.Classroom ?? "教室待定"}",
            TodoType.Custom, item.Channel, item.ScheduledTime, item.Status)
            { Kind = "Class", CourseOfferingId = item.Schedule.Enrollment.CourseOfferingId, ClassStartTime = item.ClassStartTime }).ToList();
    }
}
