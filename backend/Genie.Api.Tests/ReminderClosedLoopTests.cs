using Genie.Api.Data;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 方案第五步「提醒闭环」验收测试：
/// 1. 创建考试后生成三条默认提醒；
/// 2. 修改考试时间后重建提醒；
/// 3. 删除事件后取消提醒；
/// 4. 标记完成后不再提醒；
/// 5. 重复扫描不会产生重复提醒；
/// 6. 用户取消讲座订阅后撤销提醒；
/// 另覆盖：课程事件面向全体选课学生、后加入课程补发提醒计划、调课立即提醒。
/// </summary>
public class ReminderClosedLoopTests
{
    private static (GenieDbContext Db, CampusEventService Events, CourseService Courses, ReminderSweepService Sweep, ReminderService Reminders)
        CreateContext()
    {
        var db = TestDb.Create();
        var planner = new ReminderPlanner(db);
        return (db,
            new CampusEventService(db, planner),
            new CourseService(db, planner),
            new ReminderSweepService(db, planner),
            new ReminderService(db, planner));
    }

    // 1) 创建考试后生成三条默认提醒（提前 7 天 / 1 天 / 2 小时）
    [Fact]
    public async Task CreateExam_GeneratesThreeDefaultReminders()
    {
        var (db, events, _, _, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var start = DateTimeOffset.UtcNow.AddDays(10);

        var exam = await events.CreateAsync(user.Id,
            TestDb.CourseEventRequest(CampusEventType.Exam, "期末考试", course.Id, startTime: start),
            CancellationToken.None);

        var deliveries = await TestDb.ActiveDeliveriesAsync(db, exam.Id);
        Assert.Equal(3, deliveries.Count);
        Assert.Contains(deliveries, d => d.ScheduledTime == start.AddMinutes(-10080));
        Assert.Contains(deliveries, d => d.ScheduledTime == start.AddMinutes(-1440));
        Assert.Contains(deliveries, d => d.ScheduledTime == start.AddMinutes(-120));
    }

    // 2) 修改考试时间后重建提醒
    [Fact]
    public async Task RescheduleExam_RebuildsReminderDeliveries()
    {
        var (db, events, _, _, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var exam = await events.CreateAsync(user.Id,
            TestDb.CourseEventRequest(CampusEventType.Exam, "期末考试", course.Id,
                startTime: DateTimeOffset.UtcNow.AddDays(10)),
            CancellationToken.None);

        var newStart = DateTimeOffset.UtcNow.AddDays(15);
        await events.UpdateAsync(user.Id, exam.Id, new UpdateCampusEventRequest
        {
            EventType = CampusEventType.Exam,
            Scope = EventScope.Course,
            Title = "期末考试",
            StartTime = newStart,
            CourseOfferingId = course.Id,
            Priority = 2,
            SourceType = EventSourceType.Manual,
            Status = CampusEventStatus.Published
        }, CancellationToken.None);

        var deliveries = await TestDb.ActiveDeliveriesAsync(db, exam.Id);
        Assert.Equal(3, deliveries.Count);
        Assert.All(deliveries, d => Assert.True(
            d.ScheduledTime == newStart.AddMinutes(-10080)
            || d.ScheduledTime == newStart.AddMinutes(-1440)
            || d.ScheduledTime == newStart.AddMinutes(-120),
            "活跃提醒应基于新的考试时间重建"));
    }

    // 3) 删除事件后提醒全部清除（级联删除）
    [Fact]
    public async Task DeleteEvent_RemovesReminderDeliveries()
    {
        var (db, events, _, _, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var exam = await events.CreateAsync(user.Id,
            TestDb.CourseEventRequest(CampusEventType.Exam, "期末考试", course.Id,
                startTime: DateTimeOffset.UtcNow.AddDays(10)),
            CancellationToken.None);

        Assert.True(await events.DeleteAsync(user.Id, exam.Id, CancellationToken.None));
        Assert.Empty(await db.ReminderDeliveries.Where(d => d.EventId == exam.Id).ToListAsync());
    }

    // 4) 标记完成后不再提醒
    [Fact]
    public async Task CompleteEvent_CancelsPendingReminders()
    {
        var (db, events, _, _, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var exam = await events.CreateAsync(user.Id,
            TestDb.CourseEventRequest(CampusEventType.Exam, "期末考试", course.Id,
                startTime: DateTimeOffset.UtcNow.AddDays(10)),
            CancellationToken.None);

        var completed = await events.CompleteAsync(user.Id, exam.Id, CancellationToken.None);
        Assert.NotNull(completed);
        Assert.Equal(CampusEventStatus.Completed, completed!.Status);
        Assert.Empty(await TestDb.ActiveDeliveriesAsync(db, exam.Id));
    }

    // 5) 重复扫描不会产生重复提醒（幂等），且能补齐遗漏的提醒计划
    [Fact]
    public async Task Sweep_IsIdempotentAndFillsMissingPlans()
    {
        var (db, events, _, sweep, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var exam = await events.CreateAsync(user.Id,
            TestDb.CourseEventRequest(CampusEventType.Exam, "期末考试", course.Id,
                startTime: DateTimeOffset.UtcNow.AddDays(10)),
            CancellationToken.None);

        await sweep.SweepAsync(CancellationToken.None);
        var countAfterFirstSweep = (await TestDb.ActiveDeliveriesAsync(db, exam.Id)).Count;
        await sweep.SweepAsync(CancellationToken.None);
        Assert.Equal(countAfterFirstSweep, (await TestDb.ActiveDeliveriesAsync(db, exam.Id)).Count);

        // 人为删除全部提醒后，扫描应补齐计划
        db.ReminderDeliveries.RemoveRange(await db.ReminderDeliveries.Where(d => d.EventId == exam.Id).ToListAsync());
        await db.SaveChangesAsync();
        await sweep.SweepAsync(CancellationToken.None);
        Assert.Equal(countAfterFirstSweep, (await TestDb.ActiveDeliveriesAsync(db, exam.Id)).Count);
    }

    // 6) 用户取消讲座订阅后撤销提醒
    [Fact]
    public async Task UnsubscribeLecture_RevokesReminderDeliveries()
    {
        var (db, events, _, _, _) = CreateContext();
        var creator = await TestDb.CreateUserAsync(db, "staff@test.com");
        var student = await TestDb.CreateUserAsync(db, "b@test.com");
        var lecture = await events.CreateAsync(creator.Id, new CreateCampusEventRequest
        {
            EventType = CampusEventType.Lecture,
            Scope = EventScope.Campus,
            Title = "AI 讲座",
            StartTime = DateTimeOffset.UtcNow.AddDays(2)
        }, CancellationToken.None);

        // 创建者默认已订阅；学生订阅后生成提醒
        Assert.True(await events.SubscribeAsync(student.Id, lecture.Id, CancellationToken.None));
        Assert.NotEmpty(await db.ReminderDeliveries
            .Where(d => d.EventId == lecture.Id && d.UserId == student.Id
                && (d.Status == ReminderDeliveryStatus.Pending || d.Status == ReminderDeliveryStatus.Scheduled))
            .ToListAsync());

        // 取消订阅 → 撤销全部待触发提醒
        Assert.True(await events.UnsubscribeAsync(student.Id, lecture.Id, CancellationToken.None));
        Assert.Empty(await db.ReminderDeliveries
            .Where(d => d.EventId == lecture.Id && d.UserId == student.Id
                && (d.Status == ReminderDeliveryStatus.Pending || d.Status == ReminderDeliveryStatus.Scheduled))
            .ToListAsync());
    }

    // 7) 课程事件（考试）自动覆盖全体选课学生，无需订阅
    [Fact]
    public async Task CourseExam_GeneratesRemindersForAllEnrolledStudents()
    {
        var (db, events, courses, _, _) = CreateContext();
        var studentA = await TestDb.CreateUserAsync(db, "a@test.com");
        var studentB = await TestDb.CreateUserAsync(db, "b@test.com");
        var course = await TestDb.CreateCourseAsync(db, studentA.Id, "数据库系统");
        Assert.True(await courses.EnrollAsync(studentB.Id, course.Id, CancellationToken.None));

        var exam = await events.CreateAsync(studentA.Id,
            TestDb.CourseEventRequest(CampusEventType.Exam, "期末考试", course.Id,
                startTime: DateTimeOffset.UtcNow.AddDays(10)),
            CancellationToken.None);

        Assert.Equal(3, (await TestDb.ActiveDeliveriesAsync(db, exam.Id)).Count(d => d.UserId == studentA.Id));
        Assert.Equal(3, (await TestDb.ActiveDeliveriesAsync(db, exam.Id)).Count(d => d.UserId == studentB.Id));
    }

    // 8) 事件创建后再加入课程的学生，自动补发提醒计划
    [Fact]
    public async Task EnrollAfterEventCreated_GetsReminderPlan()
    {
        var (db, events, courses, _, _) = CreateContext();
        var studentA = await TestDb.CreateUserAsync(db, "a@test.com");
        var studentB = await TestDb.CreateUserAsync(db, "b@test.com");
        var course = await TestDb.CreateCourseAsync(db, studentA.Id, "数据库系统");
        var exam = await events.CreateAsync(studentA.Id,
            TestDb.CourseEventRequest(CampusEventType.Exam, "期末考试", course.Id,
                startTime: DateTimeOffset.UtcNow.AddDays(10)),
            CancellationToken.None);

        Assert.True(await courses.EnrollAsync(studentB.Id, course.Id, CancellationToken.None));

        Assert.Equal(3, (await TestDb.ActiveDeliveriesAsync(db, exam.Id)).Count(d => d.UserId == studentB.Id));
    }

    // 9) 调课/教室变化：发布即生成一条立即可触发的提醒，同时保留新上课时间点的提醒
    [Fact]
    public async Task ClassChange_CreatesImmediateDelivery()
    {
        var (db, events, _, _, _) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var newStart = DateTimeOffset.UtcNow.AddDays(1);

        var change = await events.CreateAsync(user.Id,
            TestDb.CourseEventRequest(CampusEventType.ClassChange, "教室临时改为 A101", course.Id,
                startTime: newStart),
            CancellationToken.None);

        var deliveries = await TestDb.ActiveDeliveriesAsync(db, change.Id);
        Assert.Contains(deliveries, d => d.ScheduledTime < newStart); // 立即提醒
        Assert.Contains(deliveries, d => d.ScheduledTime == newStart); // 新上课时间点
    }

    // 10) 用户自定义规则后，按自定义规则生成提醒；改回默认不残留旧规则
    [Fact]
    public async Task ReplaceRules_RegeneratesDeliveriesFromCustomRules()
    {
        var (db, events, _, _, reminders) = CreateContext();
        var user = await TestDb.CreateUserAsync(db, "a@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var start = DateTimeOffset.UtcNow.AddDays(10);
        var exam = await events.CreateAsync(user.Id,
            TestDb.CourseEventRequest(CampusEventType.Exam, "期末考试", course.Id, startTime: start),
            CancellationToken.None);

        var rules = await reminders.ReplaceRulesAsync(user.Id, new DTOs.Reminders.UpsertReminderRulesRequest
        {
            EventType = CampusEventType.Exam,
            Rules =
            {
                new DTOs.Reminders.ReminderRuleItem { OffsetMinutes = 30 },
                new DTOs.Reminders.ReminderRuleItem { OffsetMinutes = 4320 }
            }
        }, CancellationToken.None);

        Assert.Equal(2, rules.Count);
        var deliveries = await TestDb.ActiveDeliveriesAsync(db, exam.Id);
        Assert.Equal(2, deliveries.Count);
        Assert.Contains(deliveries, d => d.ScheduledTime == start.AddMinutes(-30));
        Assert.Contains(deliveries, d => d.ScheduledTime == start.AddMinutes(-4320));
    }
}
