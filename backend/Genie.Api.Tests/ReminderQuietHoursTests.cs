using Genie.Api.Data;
using Genie.Api.DTOs.Events;
using Genie.Api.DTOs.Reminders;
using Genie.Api.Enums;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 免打扰时段（3.5 /api/reminders/settings）验收：
/// 落在免打扰窗口内的提醒顺延到窗口结束，不丢弃提醒；支持跨午夜窗口。
/// </summary>
public class ReminderQuietHoursTests
{
    private static (GenieDbContext Db, TodoService Events, ReminderService Reminders) CreateContext()
    {
        var db = TestDb.Create();
        var planner = new ReminderPlanner(db);
        return (db, new TodoService(db, planner), new ReminderService(db, planner));
    }

    private static readonly TimeSpan Beijing = TimeSpan.FromHours(8);

    private static DateTimeOffset Local(DateTime date, int hour, int minute) =>
        new(date.Year, date.Month, date.Day, hour, minute, 0, Beijing);

    private static async Task EnableQuietHoursAsync(GenieDbContext db, Guid userId,
        int startMinute = 23 * 60, int endMinute = 7 * 60)
    {
        var user = await db.Users.SingleAsync(item => item.Id == userId);
        user.QuietHoursEnabled = true;
        user.QuietHoursStartMinute = startMinute;
        user.QuietHoursEndMinute = endMinute;
        user.TimezoneOffsetMinutes = 480;
        await db.SaveChangesAsync();
    }

    private static async Task<TodoResponse> CreateExamAsync(GenieDbContext db, TodoService events,
        Guid userId, DateTimeOffset start)
    {
        var course = await TestDb.CreateCourseAsync(db, userId, "数据库系统");
        return await events.CreateAsync(userId,
            TestDb.CourseEventRequest(TodoType.Exam, "期末考试", course.Id, startTime: start),
            CancellationToken.None);
    }

    [Fact]
    public async Task QuietHours_ShiftsReminderInsideWindow()
    {
        var (db, events, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        await EnableQuietHoursAsync(db, user.Id);

        var baseDate = DateTime.UtcNow.Date.AddDays(10);
        var start = Local(baseDate, 8, 0); // 08:00
        var exam = await CreateExamAsync(db, events, user.Id, start);

        var deliveries = await TestDb.ActiveDeliveriesAsync(db, exam.Id);
        Assert.Equal(3, deliveries.Count);
        // 提前 2 小时 = 06:00，落在 23:00–07:00 内 → 顺延到 07:00
        Assert.Contains(deliveries, d => d.ScheduledTime == Local(baseDate, 7, 0));
        Assert.DoesNotContain(deliveries, d => d.ScheduledTime == Local(baseDate, 6, 0));
        // 其余两条不在窗口内，保持原时间
        Assert.Contains(deliveries, d => d.ScheduledTime == start.AddMinutes(-1440));
        Assert.Contains(deliveries, d => d.ScheduledTime == start.AddMinutes(-10080));
    }

    [Fact]
    public async Task QuietHours_CrossesMidnight_ShiftsToNextMorning()
    {
        var (db, events, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        await EnableQuietHoursAsync(db, user.Id);

        var baseDate = DateTime.UtcNow.Date.AddDays(10);
        var start = Local(baseDate, 1, 30); // 01:30
        var exam = await CreateExamAsync(db, events, user.Id, start);

        var deliveries = await TestDb.ActiveDeliveriesAsync(db, exam.Id);
        Assert.Equal(3, deliveries.Count);
        // 提前 2 小时 = 前一日 23:30 → 跨午夜顺延到当日 07:00
        Assert.Contains(deliveries, d => d.ScheduledTime == Local(baseDate, 7, 0));
        // 提前 1 天 = 前一日 01:30 → 顺延到前一日 07:00
        Assert.Contains(deliveries, d => d.ScheduledTime == Local(baseDate.AddDays(-1), 7, 0));
        // 提前 7 天 = 7 天前 01:30 → 顺延到当日 07:00
        Assert.Contains(deliveries, d => d.ScheduledTime == Local(baseDate.AddDays(-7), 7, 0));
    }

    [Fact]
    public async Task QuietHoursDisabled_KeepsOriginalTime()
    {
        var (db, events, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");

        var baseDate = DateTime.UtcNow.Date.AddDays(10);
        var start = Local(baseDate, 8, 0);
        var exam = await CreateExamAsync(db, events, user.Id, start);

        var deliveries = await TestDb.ActiveDeliveriesAsync(db, exam.Id);
        Assert.Contains(deliveries, d => d.ScheduledTime == Local(baseDate, 6, 0));
    }

    [Fact]
    public async Task UpdateSettings_PersistsAndRebuildsPlans()
    {
        var (db, events, reminders) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");

        var baseDate = DateTime.UtcNow.Date.AddDays(10);
        var start = Local(baseDate, 8, 0);
        var exam = await CreateExamAsync(db, events, user.Id, start);
        Assert.Contains(await TestDb.ActiveDeliveriesAsync(db, exam.Id),
            d => d.ScheduledTime == Local(baseDate, 6, 0));

        var updated = await reminders.UpdateSettingsAsync(user.Id, new UpdateReminderSettingsRequest
        {
            QuietHoursEnabled = true,
            QuietHoursStartHour = 23,
            QuietHoursStartMinute = 0,
            QuietHoursEndHour = 7,
            QuietHoursEndMinute = 0
        }, CancellationToken.None);

        Assert.NotNull(updated);
        Assert.True(updated!.QuietHoursEnabled);

        var settings = await reminders.GetSettingsAsync(user.Id, CancellationToken.None);
        Assert.NotNull(settings);
        Assert.Equal(23, settings!.QuietHoursStartHour);
        Assert.Equal(0, settings.QuietHoursStartMinute);
        Assert.Equal(7, settings.QuietHoursEndHour);
        Assert.Equal(0, settings.QuietHoursEndMinute);

        // 保存后立即重建计划：窗口内的 06:00 提醒顺延到 07:00
        var deliveries = await TestDb.ActiveDeliveriesAsync(db, exam.Id);
        Assert.Contains(deliveries, d => d.ScheduledTime == Local(baseDate, 7, 0));
        Assert.DoesNotContain(deliveries, d => d.ScheduledTime == Local(baseDate, 6, 0));
    }
}
