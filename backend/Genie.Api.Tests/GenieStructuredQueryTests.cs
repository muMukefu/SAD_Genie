using Genie.Api.Data;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Genie;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 方案第六步「Genie 结构化检索」验收测试：
/// 事实来自数据库、固定模板作答、来源与最后确认时间、无数据明确说明、
/// 过期/取消/地点未定/未确认信息等边界处理，以及 QueryLog 评测埋点。
/// </summary>
public class GenieStructuredQueryTests
{
    private const int TZ_CN = 480;

    private static (GenieDbContext Db, GenieQueryService Genie, User User, CourseOffering Course)
        CreateUserWithCourse(string courseName)
    {
        var db = TestDb.Create();
        var user = TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com").GetAwaiter().GetResult();
        var course = TestDb.CreateCourseAsync(db, user.Id, courseName).GetAwaiter().GetResult();
        return (db, new GenieQueryService(db, new RuleBasedGenieIntentClassifier()), user, course);
    }

    /// <summary>服务端"今天"按北京时间计算，测试保持一致，避免跨日边界不稳定。</summary>
    private static int TodayWeekdayCn()
        => ((int)DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(TZ_CN)).DayOfWeek + 6) % 7 + 1;

    private static async Task<Guid> CreateExamAsync(GenieDbContext db, Guid userId, CourseOffering course,
        string title, DateTimeOffset start, string? location = null,
        EventSourceType sourceType = EventSourceType.Manual)
    {
        var events = new CampusEventService(db, new ReminderPlanner(db));
        var exam = await events.CreateAsync(userId, new CreateCampusEventRequest
        {
            EventType = CampusEventType.Exam, Scope = EventScope.Course, Title = title,
            StartTime = start, Location = location, CourseOfferingId = course.Id,
            SourceType = sourceType
        }, CancellationToken.None);
        return exam.Id;
    }

    // 1) 考试查询：返回时间、地点、来源与最后确认时间
    [Fact]
    public async Task ExamQuery_ReturnsTimeLocationAndSource()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        await CreateExamAsync(db, user.Id, course, "期末考试", DateTimeOffset.UtcNow.AddDays(10), "A302");

        var response = await genie.QueryAsync(user.Id, "数据库考试什么时候", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieAnswerType.Structured, response.AnswerType);
        Assert.Equal(GenieIntent.ExamQuery, response.Intent);
        Assert.Contains("《数据库系统》期末考试", response.Answer);
        Assert.Contains("A302", response.Answer);
        Assert.NotNull(response.EventId);
        Assert.Contains(response.Sources, source => source.Label == "用户录入" && source.Verified);
        Assert.False(response.HasUnverifiedSource);

        // QueryLog 埋点
        var log = await db.QueryLogs.SingleAsync();
        Assert.Equal(GenieIntent.ExamQuery, log.Intent);
        Assert.True(log.WasSuccessful);
        Assert.True(log.ResponseTimeMs >= 0);
        Assert.Contains("用户录入", log.References);
    }

    // 2) 无数据时明确说明，不猜测
    [Fact]
    public async Task ExamQuery_NoData_SaysNoInfo()
    {
        var (db, genie, user, _) = CreateUserWithCourse("数据库系统");

        var response = await genie.QueryAsync(user.Id, "数据库考试什么时候", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieAnswerType.Structured, response.AnswerType);
        Assert.Contains("《数据库系统》暂无考试安排", response.Answer);
        Assert.Null(response.EventId);
        Assert.True((await db.QueryLogs.SingleAsync()).WasSuccessful);
    }

    // 3) 课程名部分匹配："数据库"命中《数据库系统》
    [Fact]
    public async Task ExamQuery_PartialCourseName_Matches()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        await CreateExamAsync(db, user.Id, course, "期末考试", DateTimeOffset.UtcNow.AddDays(10));

        var response = await genie.QueryAsync(user.Id, "数据库什么时候考试", TZ_CN, CancellationToken.None);
        Assert.Contains("期末考试", response.Answer);
        Assert.NotNull(response.EventId);
    }

    // 4) 近期 DDL 列表：按截止时间排序
    [Fact]
    public async Task UpcomingDdl_ListsSortedDueDates()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var events = new CampusEventService(db, new ReminderPlanner(db));
        await events.CreateAsync(user.Id, new CreateCampusEventRequest
        {
            EventType = CampusEventType.Assignment, Scope = EventScope.Course, Title = "作业A",
            DueTime = DateTimeOffset.UtcNow.AddDays(5), CourseOfferingId = course.Id
        }, CancellationToken.None);
        await events.CreateAsync(user.Id, new CreateCampusEventRequest
        {
            EventType = CampusEventType.Assignment, Scope = EventScope.Course, Title = "作业B",
            DueTime = DateTimeOffset.UtcNow.AddDays(2), CourseOfferingId = course.Id
        }, CancellationToken.None);

        var response = await genie.QueryAsync(user.Id, "最近有什么ddl要交", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.UpcomingDDL, response.Intent);
        Assert.True(response.Answer.IndexOf("作业B") < response.Answer.IndexOf("作业A"), "应按截止时间排序");
    }

    // 5) 下一节课：按今天课表节次回答，并说明节次映射
    [Fact]
    public async Task NextClass_ReturnsTodaySchedules()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        db.CourseSchedules.Add(new CourseSchedule
        {
            CourseOfferingId = course.Id,
            DayOfWeek = TodayWeekdayCn(),
            StartPeriod = 3,
            EndPeriod = 4,
            Classroom = "A302",
            StartWeek = 1,
            EndWeek = 16
        });
        await db.SaveChangesAsync();

        var response = await genie.QueryAsync(user.Id, "我下节课是什么", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.NextClass, response.Intent);
        Assert.Contains("第3-4节《数据库系统》", response.Answer);
        Assert.Contains("A302", response.Answer);
        Assert.Contains("节次", response.Answer);
        Assert.Contains(response.Sources, source => source.Label == "课程表");
    }

    // 6) 调课/教室变化查询
    [Fact]
    public async Task ScheduleChange_ListsChanges()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var events = new CampusEventService(db, new ReminderPlanner(db));
        await events.CreateAsync(user.Id, new CreateCampusEventRequest
        {
            EventType = CampusEventType.ClassChange, Scope = EventScope.Course, Title = "周三课程改到周四",
            StartTime = DateTimeOffset.UtcNow.AddHours(20), Location = "B201", CourseOfferingId = course.Id
        }, CancellationToken.None);

        var response = await genie.QueryAsync(user.Id, "明天有没有调课", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.ScheduleChangeQuery, response.Intent);
        Assert.Contains("周三课程改到周四", response.Answer);
        Assert.Contains("B201", response.Answer);
    }

    // 7) 已取消的考试不返回；地点未定时明确说明
    [Fact]
    public async Task ExamQuery_CancelledExcludedAndMissingLocationStated()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var events = new CampusEventService(db, new ReminderPlanner(db));
        var cancelledExam = await events.CreateAsync(user.Id, new CreateCampusEventRequest
        {
            EventType = CampusEventType.Exam, Scope = EventScope.Course, Title = "已取消的考试",
            StartTime = DateTimeOffset.UtcNow.AddDays(3), CourseOfferingId = course.Id
        }, CancellationToken.None);
        await events.CreateAsync(user.Id, new CreateCampusEventRequest
        {
            EventType = CampusEventType.Exam, Scope = EventScope.Course, Title = "期中考试",
            StartTime = DateTimeOffset.UtcNow.AddDays(7), CourseOfferingId = course.Id
        }, CancellationToken.None);

        // 取消第一场
        await events.UpdateAsync(user.Id, cancelledExam.Id, new UpdateCampusEventRequest
        {
            EventType = CampusEventType.Exam, Scope = EventScope.Course, Title = "已取消的考试",
            StartTime = DateTimeOffset.UtcNow.AddDays(3), CourseOfferingId = course.Id,
            SourceType = EventSourceType.Manual, Status = CampusEventStatus.Cancelled
        }, CancellationToken.None);

        var response = await genie.QueryAsync(user.Id, "数据库考试什么时候", TZ_CN, CancellationToken.None);

        Assert.DoesNotContain("已取消的考试", response.Answer);
        Assert.Contains("期中考试", response.Answer);
        Assert.Contains("地点尚未确定", response.Answer);
    }

    // 8) 已过期考试：明确标注"已结束"
    [Fact]
    public async Task ExamQuery_PastExam_MarkedAsEnded()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        await CreateExamAsync(db, user.Id, course, "月考", DateTimeOffset.UtcNow.AddDays(-3));

        var response = await genie.QueryAsync(user.Id, "数据库考试什么时候", TZ_CN, CancellationToken.None);

        Assert.Contains("已结束", response.Answer);
    }

    // 9) 讲座查询：列出近期讲座并引导订阅
    [Fact]
    public async Task LectureQuery_ListsUpcomingLectures()
    {
        var (db, genie, user, _) = CreateUserWithCourse("数据库系统");
        var events = new CampusEventService(db, new ReminderPlanner(db));
        await events.CreateAsync(user.Id, new CreateCampusEventRequest
        {
            EventType = CampusEventType.Lecture, Scope = EventScope.Campus, Title = "AI 前沿讲座",
            StartTime = DateTimeOffset.UtcNow.AddDays(2), Location = "图书馆报告厅",
            Description = "主讲人：张教授，介绍大模型在教育中的应用"
        }, CancellationToken.None);

        var response = await genie.QueryAsync(user.Id, "最近有哪些讲座", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.LectureQuery, response.Intent);
        Assert.Contains("AI 前沿讲座", response.Answer);
        Assert.Contains("订阅", response.Answer);
    }

    // 10) 未确认来源（同学共享）：返回未确认提示
    [Fact]
    public async Task ExamQuery_UnverifiedSource_ShowsWarning()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        await CreateExamAsync(db, user.Id, course, "期末考试", DateTimeOffset.UtcNow.AddDays(10),
            sourceType: EventSourceType.Community);

        var response = await genie.QueryAsync(user.Id, "数据库考试什么时候", TZ_CN, CancellationToken.None);

        Assert.True(response.HasUnverifiedSource);
        Assert.Contains("尚未经确认", response.Answer);
    }

    // 11) 概念问题走通道二（当前转课程板块）；未知问题拒答
    [Theory]
    [InlineData("什么是依赖倒置原则", GenieIntent.ConceptQuery, GenieAnswerType.Concept)]
    [InlineData("what is dependency inversion principle", GenieIntent.ConceptQuery, GenieAnswerType.Concept)]
    [InlineData("今天天气怎么样", GenieIntent.Unknown, GenieAnswerType.Refused)]
    public async Task ConceptAndUnknownQuestions_AreNotAnsweredWithFacts(string question,
        GenieIntent expectedIntent, GenieAnswerType expectedAnswerType)
    {
        var (db, genie, user, _) = CreateUserWithCourse("数据库系统");

        var response = await genie.QueryAsync(user.Id, question, TZ_CN, CancellationToken.None);

        Assert.Equal(expectedIntent, response.Intent);
        Assert.Equal(expectedAnswerType, response.AnswerType);
        Assert.Empty(response.Sources);
        Assert.False((await db.QueryLogs.SingleAsync()).WasSuccessful);
    }

    // 12) 用户反馈（点赞/点踩）写入 QueryLog
    [Fact]
    public async Task Feedback_UpdatesQueryLog()
    {
        var (db, genie, user, _) = CreateUserWithCourse("数据库系统");

        var response = await genie.QueryAsync(user.Id, "数据库考试什么时候", TZ_CN, CancellationToken.None);
        Assert.True(await genie.RecordFeedbackAsync(user.Id, response.LogId, true, CancellationToken.None));
        Assert.True((await db.QueryLogs.SingleAsync()).UserFeedback);

        // 非本人的日志不可改
        var other = await TestDb.CreateUserAsync(db, "b@test.com");
        Assert.False(await genie.RecordFeedbackAsync(other.Id, response.LogId, false, CancellationToken.None));
    }

    // 13) 混合问题：事实部分结构化回答，复习建议明确标注为后续版本能力
    [Fact]
    public async Task MixedQuestion_AnswersScheduleAndDefersStudyAdvice()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        await CreateExamAsync(db, user.Id, course, "期末考试", DateTimeOffset.UtcNow.AddDays(10));

        var response = await genie.QueryAsync(user.Id, "数据库考试是什么时候，我应该重点复习什么",
            TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.ExamQuery, response.Intent);
        Assert.Contains("期末考试", response.Answer);
        Assert.Contains("复习建议", response.Answer);
    }

    // 14) 英文短语不落入概念兜底（回归：what is my next class 等）
    [Theory]
    [InlineData("any class change tomorrow", GenieIntent.ScheduleChangeQuery)]
    [InlineData("what is my next class", GenieIntent.NextClass)]
    [InlineData("what is the database exam time", GenieIntent.ExamQuery)]
    [InlineData("what ddl is due", GenieIntent.UpcomingDDL)]
    [InlineData("where is the database class", GenieIntent.LocationQuery)]
    public void Classifier_RoutesEnglishPhrasesToStructuredIntents(string question, GenieIntent expected)
    {
        Assert.Equal(expected, new RuleBasedGenieIntentClassifier().Classify(question));
    }
}
