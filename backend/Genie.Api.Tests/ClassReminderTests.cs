using Genie.Api.Data;
using Genie.Api.DTOs.Reminders;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

public class ClassReminderTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 1, 7, 7, 0, 0, TimeSpan.FromHours(8));
    }
    private static async Task<(GenieDbContext Db, User User, CourseSchedule Schedule, ClassReminderPlanner Planner)> Setup()
    {
        var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "class@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "系统设计");
        user.ClassRemindersEnabled = true;
        user.ReminderAcademicYear = course.AcademicYear;
        user.ReminderSemester = course.Semester;
        user.FirstWeekMonday = new DateOnly(2030, 1, 7);
        user.ClassReminderOffsetMinutes = 15;
        user.ClassReminderChannel = ReminderChannel.InApp;
        var schedule = new CourseSchedule { EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 1,
            StartPeriod = 1, EndPeriod = 2, StartWeek = 1, EndWeek = 3, Classroom = "教学楼101" };
        db.CourseSchedules.Add(schedule);
        await db.SaveChangesAsync();
        return (db, user, schedule, new ClassReminderPlanner(db, new FixedClock()));
    }

    [Fact]
    public async Task Generate_UsesPeriodTimeAndLeadMinutes_WithoutDuplicates()
    {
        var (db, user, schedule, planner) = await Setup();
        await using var disposable = db;
        await planner.SyncAsync(user.Id, Ct);
        await planner.SyncAsync(user.Id, Ct);
        var rows = await db.ClassReminderDeliveries.OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => { Assert.Equal(8, row.ClassStartTime.Hour); Assert.Equal(7, row.PlannedTime.Hour); Assert.Equal(45, row.PlannedTime.Minute); });
        var responses = await planner.ListAsync(user.Id, false, Ct);
        Assert.All(responses, item => { Assert.Equal("Class", item.Kind); Assert.Equal(schedule.Enrollment.CourseOfferingId, item.CourseOfferingId); Assert.Contains("101", item.EventTitle); });
        Assert.Empty(await planner.ListAsync(Guid.NewGuid(), false, Ct));
    }

    [Theory]
    [InlineData(WeekPattern.Odd, null, 2)]
    [InlineData(WeekPattern.Even, null, 1)]
    [InlineData(WeekPattern.Custom, "2,3", 2)]
    public async Task Generate_RespectsWeekPatterns(WeekPattern pattern, string? custom, int expected)
    {
        var (db, user, schedule, planner) = await Setup();
        await using var disposable = db;
        schedule.WeekPattern = pattern; schedule.CustomWeeks = custom;
        await db.SaveChangesAsync();
        await planner.SyncAsync(user.Id, Ct);
        Assert.Equal(expected, (await planner.ListAsync(user.Id, false, Ct)).Count);
    }

    [Fact]
    public async Task PendingAndWrongTerm_DoNotGenerate_ZeroOffsetIsAllowed()
    {
        var (db, user, schedule, planner) = await Setup();
        await using var disposable = db;
        var course = await db.CourseOfferings.SingleAsync();
        course.Enrollments.Single().IsConfirmed = false;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.Empty(await planner.ListAsync(user.Id, false, Ct));
        course.Enrollments.Single().IsConfirmed = true; user.ReminderSemester = "其他学期";
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.Empty(await planner.ListAsync(user.Id, false, Ct));
        user.ReminderSemester = course.Semester; user.ClassReminderOffsetMinutes = 0;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.All(await db.ClassReminderDeliveries.ToListAsync(), row => Assert.Equal(row.ClassStartTime, row.PlannedTime));
        Assert.Equal(3, (await planner.ListAsync(user.Id, false, Ct)).Count);
    }

    [Fact]
    public async Task QuietHours_ShiftWithoutSendingAfterClassStarts()
    {
        var (db, user, _, planner) = await Setup();
        await using var disposable = db;
        user.QuietHoursEnabled = true; user.QuietHoursStartMinute = 23 * 60; user.QuietHoursEndMinute = 7 * 60 + 50;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.All(await db.ClassReminderDeliveries.ToListAsync(), row => Assert.Equal(50, row.ScheduledTime.Minute));
        user.QuietHoursEndMinute = 9 * 60;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.Empty(await planner.ListAsync(user.Id, false, Ct));
    }

    [Fact]
    public async Task DisableOrWithdraw_CancelsPending_TriggeredHistoryIsNotRecreated()
    {
        var (db, user, schedule, planner) = await Setup();
        await using var disposable = db;
        await planner.SyncAsync(user.Id, Ct);
        var row = await db.ClassReminderDeliveries.FirstAsync();
        row.Status = ReminderDeliveryStatus.Triggered;
        user.InAppRemindersEnabled = false;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.Empty(await planner.ListAsync(user.Id, false, Ct));
        user.InAppRemindersEnabled = true;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.Equal(2, (await planner.ListAsync(user.Id, false, Ct)).Count);
        Assert.Single(await planner.ListAsync(user.Id, true, Ct));
        var enrollment = await db.Enrollments.SingleAsync(); enrollment.Status = EnrollmentStatus.Archived;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.Empty(await planner.ListAsync(user.Id, false, Ct));
    }

    [Fact]
    public async Task ScheduleChange_ReplacesPending_AndPreservesSnoozeDuringPolling()
    {
        var (db, user, schedule, planner) = await Setup();
        await using var disposable = db;
        await planner.SyncAsync(user.Id, Ct);
        var row = await db.ClassReminderDeliveries.FirstAsync();
        var snoozed = row.ScheduledTime.AddMinutes(5); row.ScheduledTime = snoozed;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        Assert.Equal(snoozed, row.ScheduledTime);
        schedule.StartPeriod = 3;
        await db.SaveChangesAsync(); await planner.SyncAsync(user.Id, Ct);
        var active = await planner.ListAsync(user.Id, false, Ct);
        Assert.Equal(3, active.Count);
        Assert.All(active, item => Assert.Equal(10, item.ClassStartTime!.Value.Hour));
        Assert.Equal(ReminderDeliveryStatus.Cancelled, row.Status);
    }

    [Theory]
    [InlineData(TodoType.Assignment)]
    [InlineData(TodoType.Custom)]
    [InlineData(TodoType.Exam)]
    [InlineData(TodoType.Lecture)]
    [InlineData(TodoType.Defense)]
    public async Task MissedDefaultOffsets_ScheduleOnceAtDeadline(TodoType type)
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "short@test.com");
        var planner = new ReminderPlanner(db);
        var todo = new Todo { Title = "临时待办", Type = type, OwnerUserId = user.Id,
            CreatedByUserId = user.Id, DueTime = DateTimeOffset.UtcNow.AddMinutes(2) };
        db.Todos.Add(todo);
        await db.SaveChangesAsync();
        await planner.RebuildAsync(todo, user.Id, Ct);
        await planner.RebuildAsync(todo, user.Id, Ct);
        var pending = await new ReminderService(db, planner).GetPendingAsync(user.Id, Ct);
        var reminder = Assert.Single(pending);
        Assert.Equal(todo.DueTime, reminder.ScheduledTime);
        Assert.Equal(ReminderChannel.LocalNotification, reminder.Channel);
        todo.DueTime = DateTimeOffset.UtcNow.AddMinutes(-1);
        await planner.RebuildAsync(todo, user.Id, Ct);
        Assert.Empty(await TestDb.ActiveDeliveriesAsync(db, todo.Id));
    }

    [Fact]
    public async Task DeadlineFallback_RespectsQuietHoursAndChannelSettings()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "quiet@test.com");
        var planner = new ReminderPlanner(db);
        var due = DateTimeOffset.UtcNow.AddMinutes(2);
        var todo = new Todo { Title = "临时作业", Type = TodoType.Assignment, OwnerUserId = user.Id,
            CreatedByUserId = user.Id, DueTime = due };
        db.Todos.Add(todo);
        user.QuietHoursEnabled = true;
        user.TimezoneOffsetMinutes = 0;
        var minute = due.Hour * 60 + due.Minute;
        user.QuietHoursStartMinute = (minute + 1430) % 1440;
        user.QuietHoursEndMinute = (minute + 10) % 1440;
        await db.SaveChangesAsync();
        await planner.RebuildAsync(todo, user.Id, Ct);
        Assert.Empty(await TestDb.ActiveDeliveriesAsync(db, todo.Id));
        user.QuietHoursStartMinute = (minute + 5) % 1440;
        user.LocalNotificationsEnabled = false;
        await db.SaveChangesAsync();
        await planner.RebuildAsync(todo, user.Id, Ct);
        var row = Assert.Single(await TestDb.ActiveDeliveriesAsync(db, todo.Id));
        Assert.Equal(due, row.ScheduledTime);
        Assert.Equal(ReminderChannel.InApp, row.Channel);
    }

    [Fact]
    public async Task ZeroOffset_CanNotifyAtDeadline_AndCompletionCancelsIt()
    {
        var (db, user, _, _) = await Setup();
        await using var disposable = db;
        var planner = new ReminderPlanner(db);
        var todo = new Todo { Title = "截止提醒", Type = TodoType.Custom, Status = TodoStatus.Published,
            OwnerUserId = user.Id, CreatedByUserId = user.Id, DueTime = DateTimeOffset.UtcNow.AddMinutes(2) };
        db.Todos.Add(todo);
        db.ReminderRules.Add(new ReminderRule { UserId = user.Id, Type = todo.Type,
            Channel = ReminderChannel.LocalNotification, OffsetMinutes = 0, Enabled = true, RespectQuietHours = false });
        await db.SaveChangesAsync();
        await planner.RebuildAsync(todo, user.Id, Ct);
        var service = new ReminderService(db, planner);
        var pending = await service.GetPendingAsync(user.Id, Ct);
        Assert.Contains(pending, item => item.EventId == todo.Id && item.ScheduledTime == todo.DueTime);
        todo.Status = TodoStatus.Completed;
        await db.SaveChangesAsync();
        await planner.RebuildAsync(todo, user.Id, Ct);
        Assert.DoesNotContain(await service.GetPendingAsync(user.Id, Ct), item => item.EventId == todo.Id);
    }

    [Fact]
    public async Task ChannelSwitches_AffectDefaultTodoPlans_AndPersist()
    {
        var (db, user, _, _) = await Setup();
        await using var disposable = db;
        var planner = new ReminderPlanner(db);
        var service = new ReminderService(db, planner);
        var todo = new Todo { Title = "测试待办", Type = TodoType.Custom, Status = TodoStatus.Published,
            OwnerUserId = user.Id, CreatedByUserId = user.Id, DueTime = DateTimeOffset.UtcNow.AddDays(3) };
        db.Todos.Add(todo); await db.SaveChangesAsync();
        await service.UpdateSettingsAsync(user.Id, new UpdateReminderSettingsRequest { InAppRemindersEnabled = true, LocalNotificationsEnabled = false }, Ct);
        var pending = await service.GetPendingAsync(user.Id, Ct);
        Assert.Contains(pending, item => item.EventId == todo.Id && item.Channel == ReminderChannel.InApp);
        await service.UpdateSettingsAsync(user.Id, new UpdateReminderSettingsRequest { InAppRemindersEnabled = false, LocalNotificationsEnabled = false }, Ct);
        Assert.Empty(await service.GetPendingAsync(user.Id, Ct));
        var settings = await service.GetSettingsAsync(user.Id, Ct);
        Assert.False(settings!.InAppRemindersEnabled); Assert.False(settings.LocalNotificationsEnabled);
    }

    [Fact]
    public async Task Withdraw_KeepsSentHistoryAndCancelsPending()
    {
        var (db, user, schedule, planner) = await Setup();
        await using var disposable = db;
        await planner.SyncAsync(user.Id, Ct);
        var sent = await db.ClassReminderDeliveries.FirstAsync();
        sent.Status = ReminderDeliveryStatus.Triggered;
        await db.SaveChangesAsync();
        var courses = new CourseService(db, new ReminderPlanner(db), new Services.Ics.IcsParser(), null!);
        await courses.DeleteAsync(user.Id, schedule.Enrollment.CourseOfferingId, Ct);
        Assert.Empty(await planner.ListAsync(user.Id, false, Ct));
        Assert.Single(await planner.ListAsync(user.Id, true, Ct));
        Assert.Equal(2, await db.ClassReminderDeliveries.CountAsync(d => d.Status == ReminderDeliveryStatus.Cancelled));
    }
}
