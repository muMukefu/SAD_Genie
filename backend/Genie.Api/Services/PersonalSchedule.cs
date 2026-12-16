using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

internal record PersonalSchedule(Guid CourseId, string Name, string AcademicYear, string Semester,
    DateOnly FirstWeekMonday, CourseSchedule Slot)
{
    internal static async Task<List<PersonalSchedule>> OnDateAsync(GenieDbContext db, Guid userId, DateOnly date, CancellationToken ct)
    {
        var rows = await ForWeekdaysAsync(db, userId, new[] { Weekday(date) }, ct);
        return OnDate(rows, date).ToList();
    }

    // 多日查询只读取一次本人的排课，逐日按各自的校历筛选。缺少校历时保留候选，供调用方标记待核对。
    internal static IEnumerable<PersonalSchedule> OnDate(IEnumerable<PersonalSchedule> rows, DateOnly date)
    {
        var day = Weekday(date);
        return rows.Where(row => row.Slot.DayOfWeek == day &&
            (row.FirstWeekMonday == default || (date >= row.FirstWeekMonday &&
                CourseService.IsActiveInWeek(row.Slot, (date.DayNumber - row.FirstWeekMonday.DayNumber) / 7 + 1))));
    }

    private static int Weekday(DateOnly date) => ((int)date.DayOfWeek + 6) % 7 + 1;

    internal static Task<List<PersonalSchedule>> ForWeekdaysAsync(GenieDbContext db, Guid userId,
        int[] weekdays, CancellationToken ct)
        => db.CourseSchedules.AsNoTracking()
            .Where(s => weekdays.Contains(s.DayOfWeek) && s.Enrollment.UserId == userId &&
                s.Enrollment.IsConfirmed && s.Enrollment.Status == EnrollmentStatus.Active)
            .OrderBy(s => s.StartPeriod)
            .Select(s => new PersonalSchedule(s.Enrollment.CourseOfferingId,
                s.Enrollment.DisplayName ?? s.Enrollment.CourseOffering.Name,
                s.Enrollment.CourseOffering.AcademicYear, s.Enrollment.CourseOffering.Semester,
                db.TermCalendars.Where(t => t.UserId == userId &&
                    t.AcademicYear == s.Enrollment.CourseOffering.AcademicYear &&
                    t.Semester == s.Enrollment.CourseOffering.Semester)
                    .Select(t => t.FirstWeekMonday).FirstOrDefault(), s))
            .ToListAsync(ct);
}
