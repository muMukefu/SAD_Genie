using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Genie;
using Genie.Api.Services.Ics;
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
        var (db, genie, _) = GenieTestFactory.Create();
        var user = TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com").GetAwaiter().GetResult();
        var course = TestDb.CreateCourseAsync(db, user.Id, courseName).GetAwaiter().GetResult();
        return (db, genie, user, course);
    }

    /// <summary>服务端"今天"按北京时间计算，测试保持一致，避免跨日边界不稳定。</summary>
    private static int TodayWeekdayCn()
        => ((int)DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(TZ_CN)).DayOfWeek + 6) % 7 + 1;

    private static async Task<Guid> CreateExamAsync(GenieDbContext db, Guid userId, CourseOffering course,
        string title, DateTimeOffset start, string? location = null,
        EventSourceType sourceType = EventSourceType.Manual)
    {
        var events = new TodoService(db, new ReminderPlanner(db));
        var exam = await events.CreateAsync(userId, new CreateTodoRequest
        {
            Type = TodoType.Exam, Scope = EventScope.Course, Title = title,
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
        var events = new TodoService(db, new ReminderPlanner(db));
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Assignment, Scope = EventScope.Course, Title = "作业A",
            DueTime = DateTimeOffset.UtcNow.AddDays(5), CourseOfferingId = course.Id
        }, CancellationToken.None);
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Assignment, Scope = EventScope.Course, Title = "作业B",
            DueTime = DateTimeOffset.UtcNow.AddDays(2), CourseOfferingId = course.Id
        }, CancellationToken.None);

        var response = await genie.QueryAsync(user.Id, "最近有什么ddl要交", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.UpcomingDDL, response.Intent);
        Assert.True(response.Answer.IndexOf("作业B") < response.Answer.IndexOf("作业A"), "应按截止时间排序");
    }

    // 5) 下一节课：按日期选最近一节，而不是列出整天课程。
    [Fact]
    public async Task NextClass_ReturnsTodaySchedules()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var tomorrow = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(TZ_CN)).DateTime).AddDays(1);
        var monday = tomorrow.AddDays(-(((int)tomorrow.DayOfWeek + 6) % 7));
        db.TermCalendars.Add(new TermCalendar { UserId = user.Id, AcademicYear = course.AcademicYear,
            Semester = course.Semester, FirstWeekMonday = monday });
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = course.Enrollments.Single().Id,
            DayOfWeek = ((int)tomorrow.DayOfWeek + 6) % 7 + 1,
            StartPeriod = 3,
            EndPeriod = 4,
            Classroom = "A302",
            StartWeek = 1,
            EndWeek = 16
        });
        await db.SaveChangesAsync();

        var response = await genie.QueryAsync(user.Id, "明天下节课是什么", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.NextClass, response.Intent);
        Assert.Contains("第3-4节《数据库系统》", response.Answer);
        Assert.Contains("A302", response.Answer);
        Assert.Contains("下一节课", response.Answer);
        Assert.Contains(response.Sources, source => source.Label == "课程表");
    }

    // 5b) 下下节：取当前时刻起的第二个课次，不能被当成课程名或“下一节”。
    [Fact]
    public async Task NextNextClass_ReturnsSecondUpcomingSlot()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(TZ_CN)).DateTime);
        var first = today.AddDays(1);
        var second = today.AddDays(2);
        var monday = first.AddDays(-(((int)first.DayOfWeek + 6) % 7));
        db.TermCalendars.Add(new TermCalendar { UserId = user.Id, AcademicYear = course.AcademicYear,
            Semester = course.Semester, FirstWeekMonday = monday });
        var enrollment = course.Enrollments.Single();
        db.CourseSchedules.AddRange(
            new CourseSchedule
            {
                EnrollmentId = enrollment.Id, DayOfWeek = ((int)first.DayOfWeek + 6) % 7 + 1,
                StartPeriod = 3, EndPeriod = 4, Classroom = "A302", StartWeek = 1, EndWeek = 16
            },
            new CourseSchedule
            {
                EnrollmentId = enrollment.Id, DayOfWeek = ((int)second.DayOfWeek + 6) % 7 + 1,
                StartPeriod = 5, EndPeriod = 6, Classroom = "B101", StartWeek = 1, EndWeek = 16
            });
        await db.SaveChangesAsync();

        var next = await genie.QueryAsync(user.Id, "我下节课是什么", TZ_CN, CancellationToken.None);
        var nextNext = await genie.QueryAsync(user.Id, "我下节课是什么？下下节呢？", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.NextClass, nextNext.Intent);
        Assert.Contains("第3-4节", next.Answer);
        Assert.DoesNotContain("未匹配到你提到的课程", nextNext.Answer);
        Assert.Contains("下下节课", nextNext.Answer);
        Assert.Contains("第5-6节", nextNext.Answer);
        Assert.Contains("B101", nextNext.Answer);
    }

    // 6) 已取消的考试不返回；地点未定时明确说明
    [Fact]
    public async Task ExamQuery_CancelledExcludedAndMissingLocationStated()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var events = new TodoService(db, new ReminderPlanner(db));
        var cancelledExam = await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Exam, Scope = EventScope.Course, Title = "已取消的考试",
            StartTime = DateTimeOffset.UtcNow.AddDays(3), CourseOfferingId = course.Id
        }, CancellationToken.None);
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Exam, Scope = EventScope.Course, Title = "期中考试",
            StartTime = DateTimeOffset.UtcNow.AddDays(7), CourseOfferingId = course.Id
        }, CancellationToken.None);

        // 取消第一场
        await events.UpdateAsync(user.Id, cancelledExam.Id, new UpdateTodoRequest
        {
            Type = TodoType.Exam, Scope = EventScope.Course, Title = "已取消的考试",
            StartTime = DateTimeOffset.UtcNow.AddDays(3), CourseOfferingId = course.Id,
            SourceType = EventSourceType.Manual, Status = TodoStatus.Cancelled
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
        var events = new TodoService(db, new ReminderPlanner(db));
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Lecture, Scope = EventScope.Campus, Title = "AI 前沿讲座",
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

    // 15) 口语化课表问法：时间短语 + "课"（回归：这些问法曾全部落入 Unknown 被拒答）
    [Theory]
    [InlineData("明天有啥课", GenieIntent.NextClass)]
    [InlineData("明天有课吗", GenieIntent.NextClass)]
    [InlineData("明天几节课", GenieIntent.NextClass)]
    [InlineData("明天课程安排", GenieIntent.NextClass)]
    [InlineData("明天的课", GenieIntent.NextClass)]
    [InlineData("明天上课吗", GenieIntent.NextClass)]
    public void Classifier_RoutesColloquialTimetableQuestions(string question, GenieIntent expected)
    {
        Assert.Equal(expected, new RuleBasedGenieIntentClassifier().Classify(question));
    }

    // 16) 课程简称能命中，且不会把其它科目的考试混进来
    [Fact]
    public async Task ExamQuery_AbbreviationMatchesOnlyThatCourse()
    {
        var (db, genie, user, mathCourse) = CreateUserWithCourse("高等数学");
        var other = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        await CreateExamAsync(db, user.Id, mathCourse, "数学期末考试", DateTimeOffset.UtcNow.AddDays(10));
        await CreateExamAsync(db, user.Id, other, "数据库期末考试", DateTimeOffset.UtcNow.AddDays(10));

        var response = await genie.QueryAsync(user.Id, "高数考试什么时候", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.ExamQuery, response.Intent);
        Assert.Contains("数学期末考试", response.Answer);
        Assert.DoesNotContain("数据库期末考试", response.Answer);
    }

    // 17) 没提课程名时反问，而不是把全部课程的考试混在一起回答
    [Fact]
    public async Task ExamQuery_WithoutCourseName_AsksWhichCourse()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        await CreateExamAsync(db, user.Id, course, "期末考试", DateTimeOffset.UtcNow.AddDays(10));

        var response = await genie.QueryAsync(user.Id, "考试什么时候", TZ_CN, CancellationToken.None);

        Assert.Contains("你想查哪门课的考试", response.Answer);
        Assert.Contains("《数据库系统》", response.Answer);
        Assert.DoesNotContain("期末考试：", response.Answer);
    }

    // 18) 整周课表要覆盖整周，不能只查范围首日（回归：这周/下周只返回周一）
    [Fact]
    public async Task WeekQuestion_CoversEveryWeekday()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        db.CourseSchedules.AddRange(
            new CourseSchedule
            {
                EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
                StartWeek = 1, EndWeek = 16, Classroom = "A101"
            },
            new CourseSchedule
            {
                EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 3, StartPeriod = 3, EndPeriod = 4,
                StartWeek = 1, EndWeek = 16, Classroom = "B202"
            });
        await db.SaveChangesAsync();

        var response = await genie.QueryAsync(user.Id, "这周有什么课", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.NextClass, response.Intent);
        Assert.Contains("周一", response.Answer);
        Assert.Contains("周三", response.Answer);
        var nextWeek = await genie.QueryAsync(user.Id, "下周有什么课", TZ_CN, CancellationToken.None);
        Assert.Contains("周一", nextWeek.Answer);
        Assert.Contains("周三", nextWeek.Answer);
    }

    // 19) 退课类问题不应被"时间 + 课"规则当成查课表
    [Fact]
    public async Task DropCourseQuestion_IsNotTimetable()
    {
        var (_, genie, user, _) = CreateUserWithCourse("数据库系统");

        var response = await genie.QueryAsync(user.Id, "明天可以退课吗", TZ_CN, CancellationToken.None);

        Assert.Equal(GenieIntent.Unknown, response.Intent);
        Assert.Equal(GenieAnswerType.Refused, response.AnswerType);
    }

    // 20) 同时存在《高等数学A》《高等数学B》时，输入全名应只命中一门
    [Fact]
    public async Task ExamQuery_FullName_ResolvesAmbiguity()
    {
        var (db, genie, user, courseA) = CreateUserWithCourse("高等数学A");
        var courseB = await TestDb.CreateCourseAsync(db, user.Id, "高等数学B");
        await CreateExamAsync(db, user.Id, courseA, "数学A期末考试", DateTimeOffset.UtcNow.AddDays(10));
        await CreateExamAsync(db, user.Id, courseB, "数学B期末考试", DateTimeOffset.UtcNow.AddDays(10));

        var response = await genie.QueryAsync(user.Id, "高等数学A考试什么时候", TZ_CN, CancellationToken.None);

        Assert.Contains("数学A期末考试", response.Answer);
        Assert.DoesNotContain("数学B期末考试", response.Answer);
    }

    // 21) 点名了课程但没匹配上时，DDL 不能退化成全部课程
    [Fact]
    public async Task DdlQuery_UnmatchedCourse_AsksWhichCourse()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var events = new TodoService(db, new ReminderPlanner(db));
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Assignment, Scope = EventScope.Course, Title = "数据库作业",
            DueTime = DateTimeOffset.UtcNow.AddDays(2), CourseOfferingId = course.Id
        }, CancellationToken.None);

        var response = await genie.QueryAsync(user.Id, "操作系统的DDL什么时候", TZ_CN, CancellationToken.None);

        Assert.Contains("你想查哪门课的作业", response.Answer);
        Assert.DoesNotContain("数据库作业", response.Answer);
    }

    // 22) "大后天"按请求时区计算日界，不受服务器时区影响
    [Fact]
    public async Task DdlAfterTomorrow_UsesRequestTimeZone()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var requestedOffset = TimeZoneInfo.Local.GetUtcOffset(DateTimeOffset.UtcNow) == TimeSpan.FromHours(8) ? 0 : TZ_CN;
        var offset = TimeSpan.FromMinutes(requestedOffset);
        var localNow = DateTimeOffset.UtcNow.ToOffset(offset);
        var today = new DateTimeOffset(localNow.Year, localNow.Month, localNow.Day, 0, 0, 0, offset);
        var inWindow = today.AddDays(3);
        var closingMinute = today.AddDays(4).AddMinutes(-1);
        var outWindow = inWindow.AddMinutes(-1);

        var events = new TodoService(db, new ReminderPlanner(db));
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Assignment, Scope = EventScope.Course, Title = "目标日作业",
            DueTime = inWindow, CourseOfferingId = course.Id
        }, CancellationToken.None);
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Assignment, Scope = EventScope.Course, Title = "前一日作业",
            DueTime = outWindow, CourseOfferingId = course.Id
        }, CancellationToken.None);
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Assignment, Scope = EventScope.Course, Title = "目标日末尾作业",
            DueTime = closingMinute, CourseOfferingId = course.Id
        }, CancellationToken.None);

        var response = await genie.QueryAsync(user.Id, "大后天有什么作业", requestedOffset, CancellationToken.None);

        Assert.Contains("目标日作业", response.Answer);
        Assert.Contains("目标日末尾作业", response.Answer);
        Assert.DoesNotContain("前一日作业", response.Answer);
    }

    [Fact]
    public async Task ExamQuery_ResolvesEachMentionAndDiscardsOverlappingAliases()
    {
        var (db, genie, user, discreteA) = CreateUserWithCourse("离散数学A");
        var discreteB = await TestDb.CreateCourseAsync(db, user.Id, "离散数学B");
        var database = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        database.Code = "CS210";
        await db.SaveChangesAsync();
        var date = DateTimeOffset.UtcNow.AddDays(5);
        await CreateExamAsync(db, user.Id, discreteA, "A卷", date);
        await CreateExamAsync(db, user.Id, discreteB, "B卷", date);
        await CreateExamAsync(db, user.Id, database, "数据库考试卷", date);

        foreach (var query in new[] { "离散数学A和数据库考试什么时候", "离散A和CS210考试什么时候" })
        {
            var response = await genie.QueryAsync(user.Id, query, TZ_CN, CancellationToken.None);
            Assert.Contains("A卷", response.Answer);
            Assert.Contains("数据库考试卷", response.Answer);
            Assert.DoesNotContain("B卷", response.Answer);
        }
        var ambiguous = await genie.QueryAsync(user.Id, "离散考试什么时候", TZ_CN, CancellationToken.None);
        Assert.Contains("可能对应多门课", ambiguous.Answer);
    }

    [Fact]
    public async Task DdlQuery_UsesMultipleDatesAndCourseMentionsInEitherOrder()
    {
        var (db, genie, user, database) = CreateUserWithCourse("数据库系统");
        var math = await TestDb.CreateCourseAsync(db, user.Id, "高等数学");
        var other = await TestDb.CreateCourseAsync(db, user.Id, "大学英语");
        var todo = new TodoService(db, new ReminderPlanner(db));
        var date = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.FromHours(8));
        foreach (var (course, title, due) in new[]
                 {
                     (database, "库作业", date), (math, "数学作业", date.AddDays(2)),
                     (database, "中间日作业", date.AddDays(1)), (other, "英语作业", date),
                     (database, "另一日的库作业", date.AddDays(2)), (math, "另一日的数学作业", date)
                 })
            await todo.CreateAsync(user.Id, TestDb.CourseEventRequest(TodoType.Assignment, title, course.Id, dueTime: due),
                CancellationToken.None);

        var response = await genie.QueryAsync(user.Id, "2026-12-18和2026-12-20有什么DDL，数据库和高数的", TZ_CN, CancellationToken.None);
        Assert.Contains("库作业", response.Answer);
        Assert.Contains("数学作业", response.Answer);
        Assert.DoesNotContain("英语作业", response.Answer);
        Assert.DoesNotContain("中间日作业", response.Answer);
        var paired = await genie.QueryAsync(user.Id, "2026-12-18的数据库和2026-12-20的高数分别有什么作业", TZ_CN, CancellationToken.None);
        Assert.Contains("库作业", paired.Answer);
        Assert.Contains("数学作业", paired.Answer);
        Assert.DoesNotContain("另一日的", paired.Answer);
        var global = await genie.QueryAsync(user.Id, "2026-12-18有什么作业", TZ_CN, CancellationToken.None);
        Assert.Contains("英语作业", global.Answer);
        var range = await genie.QueryAsync(user.Id, "2026-12-18到2026-12-20数据库系统DDL", TZ_CN, CancellationToken.None);
        Assert.Contains("中间日作业", range.Answer);
        Assert.DoesNotContain("英语作业", range.Answer);
        var unknown = await genie.QueryAsync(user.Id, "2026-12-18的DDL什么时候截止，操作系统那门课的", TZ_CN, CancellationToken.None);
        Assert.Contains("你想查哪门课的作业", unknown.Answer);
        Assert.DoesNotContain("库作业", unknown.Answer);
    }

    [Theory]
    [InlineData("周五有什么作业")]
    [InlineData("明日有什么作业")]
    public async Task DdlQuery_DoesNotTreatDateAsCourse(string question)
    {
        var (_, genie, user, _) = CreateUserWithCourse("数据库系统");
        var response = await genie.QueryAsync(user.Id, question, TZ_CN, CancellationToken.None);
        Assert.Contains("没有截止的作业", response.Answer);
    }

    [Fact]
    public async Task Ddl_PunctuationPreservesCourseDatePairs()
    {
        var (db, genie, user, math) = CreateUserWithCourse("高等数学");
        var database = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var todo = new TodoService(db, new ReminderPlanner(db));
        var today = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(TZ_CN));
        foreach (var course in new[] { math, database })
        foreach (var day in new[] { 1, 2 })
            await todo.CreateAsync(user.Id, TestDb.CourseEventRequest(TodoType.Assignment,
                course.Name + day, course.Id, dueTime: today.AddDays(day)), CancellationToken.None);

        var reply = await genie.QueryAsync(user.Id, "明天高数和后天数据库，分别有什么作业", TZ_CN, default);
        Assert.Contains("高等数学1", reply.Answer);
        Assert.Contains("数据库系统2", reply.Answer);
        Assert.DoesNotContain("高等数学2", reply.Answer);
        Assert.DoesNotContain("数据库系统1", reply.Answer);
    }

    [Fact]
    public async Task Ddl_WeekdayListInheritsNextWeek()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var todo = new TodoService(db, new ReminderPlanner(db));
        var monday = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(TZ_CN)).AddDays(8 - TodayWeekdayCn());
        foreach (var day in new[] { -3, 2, 3, 4 })
            await todo.CreateAsync(user.Id, TestDb.CourseEventRequest(TodoType.Assignment,
                $"任务{day}", course.Id, dueTime: monday.AddDays(day)), default);

        var reply = await genie.QueryAsync(user.Id, "下周三和周五有什么作业", TZ_CN, default);
        Assert.Contains("任务2", reply.Answer);
        Assert.Contains("任务4", reply.Answer);
        Assert.DoesNotContain("任务-3", reply.Answer);
        Assert.DoesNotContain("任务3", reply.Answer);
    }

    [Theory]
    [InlineData("明天操作系统有课吗")]
    [InlineData("明天和后天有什么课")]
    public async Task Timetable_RespectsNamedCourseAndAllDays(string question)
    {
        var (db, genie, user, math) = CreateUserWithCourse("高等数学");
        for (var day = 1; day <= 3; day++)
            db.CourseSchedules.Add(new CourseSchedule
            {
                EnrollmentId = math.Enrollments.Single().Id, DayOfWeek = (TodayWeekdayCn() - 1 + day) % 7 + 1,
                StartWeek = 1, EndWeek = 16, StartPeriod = 1, EndPeriod = 2, Classroom = $"教室{day}"
            });
        await db.SaveChangesAsync();
        var reply = await genie.QueryAsync(user.Id, question, TZ_CN, default);
        if (question.Contains("操作系统"))
        {
            Assert.Contains("未匹配", reply.Answer);
            Assert.DoesNotContain("教室1", reply.Answer);
            return;
        }
        Assert.Contains("教室1", reply.Answer);
        Assert.Contains("教室2", reply.Answer);
        Assert.DoesNotContain("教室3", reply.Answer);
    }

    [Fact]
    public async Task Ddl_AdjacentCourseCodeDisambiguatesSameName()
    {
        var (db, genie, user, math) = CreateUserWithCourse("高等数学");
        var old = await TestDb.CreateCourseAsync(db, user.Id, "高等数学");
        math.Code = "MA102";
        old.Code = "MA101";
        old.AcademicYear = "2025-2026";
        await db.SaveChangesAsync();
        var todo = new TodoService(db, new ReminderPlanner(db));
        foreach (var course in new[] { math, old })
            await todo.CreateAsync(user.Id, TestDb.CourseEventRequest(TodoType.Assignment,
                course.Code!, course.Id, dueTime: DateTimeOffset.UtcNow.AddDays(1)), default);
        foreach (var question in new[] { "明天高等数学 MA102 有什么作业", "明天MA102高等数学有什么作业" })
        {
            var reply = await genie.QueryAsync(user.Id, question, TZ_CN, default);
            Assert.Contains("MA102", reply.Answer);
            Assert.DoesNotContain("MA101", reply.Answer);
        }
    }

    [Fact]
    public async Task Timetable_UsesImportedCalendarAndSupportsParityAndCustomWeeks()
    {
        var (db, genie, _) = GenieTestFactory.Create();
        var user = await TestDb.CreateUserAsync(db, "calendar@test.com");
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var import = new IcsImportConfirmRequest
        {
            Source = "ics",
            Courses = new()
            {
                new IcsCourseDraft("数据库系统", "CS210", null, "2026-2027", "1", new[]
                {
                    new IcsScheduleDraft(1, 1, 2, 1, 4, WeekPattern.Odd, null, "单周教室"),
                    new IcsScheduleDraft(1, 1, 2, 1, 4, WeekPattern.Even, null, "双周教室"),
                    new IcsScheduleDraft(3, 3, 4, 1, 4, WeekPattern.Custom, "3", "自定义周教室")
                }, Array.Empty<string>())
            }
        };
        await courses.ConfirmIcsImportAsync(user.Id, import, CancellationToken.None);
        var unanchored = await genie.QueryAsync(user.Id, "2026-09-21有什么课", TZ_CN, CancellationToken.None);
        Assert.Contains("缺少学期起始日期", unanchored.Answer);
        Assert.Contains("第 1–4 周的单周", unanchored.Answer);
        var explicitWeek = await genie.QueryAsync(user.Id, "第三教学周周一的课", TZ_CN, CancellationToken.None);
        Assert.Contains("单周教室", explicitWeek.Answer);
        Assert.DoesNotContain("双周教室", explicitWeek.Answer);

        var enrollment = await db.Enrollments.SingleAsync(item => item.UserId == user.Id);
        enrollment.Status = EnrollmentStatus.Archived;
        await db.SaveChangesAsync();
        import.FirstWeekMonday = new DateOnly(2026, 9, 7);
        var imported = await courses.ConfirmIcsImportAsync(user.Id, import, CancellationToken.None);
        Assert.Equal(1, imported.ImportedCount);
        Assert.Single(await db.Enrollments.Where(enrollment => enrollment.UserId == user.Id).ToListAsync());
        Assert.Equal(EnrollmentStatus.Active, enrollment.Status);

        var third = await genie.QueryAsync(user.Id, "2026-09-21至2026-09-27有什么课", TZ_CN, CancellationToken.None);
        Assert.Contains("单周教室", third.Answer);
        Assert.Contains("自定义周教室", third.Answer);
        Assert.DoesNotContain("双周教室", third.Answer);

        var fourth = await genie.QueryAsync(user.Id, "第4教学周有什么课", TZ_CN, CancellationToken.None);
        Assert.Contains("双周教室", fourth.Answer);
        Assert.DoesNotContain("单周教室", fourth.Answer);
        Assert.DoesNotContain("自定义周教室", fourth.Answer);
        var afterTerm = await genie.QueryAsync(user.Id, "2026-10-05有什么课", TZ_CN, CancellationToken.None);
        Assert.Contains("没有课", afterTerm.Answer);
        var custom = await genie.QueryAsync(user.Id, "特殊周的课表", TZ_CN, CancellationToken.None);
        Assert.Contains("自定义周教室", custom.Answer);
        Assert.DoesNotContain("双周教室", custom.Answer);
    }

    [Fact]
    public async Task LinkedTodos_UsePersonalNameAndKeepCourseDatePairs()
    {
        var (db, genie, user, math) = CreateUserWithCourse("高等数学");
        var database = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var mine = math.Enrollments.Single();
        mine.DisplayName = "微积分";
        var mate = await TestDb.CreateUserAsync(db, "mate@example.com");
        var theirs = new Enrollment { UserId = mate.Id, CourseOfferingId = math.Id, IsConfirmed = true };
        db.Enrollments.Add(theirs);
        await db.SaveChangesAsync();
        var todos = new TodoService(db, new ReminderPlanner(db));
        var date = new DateTimeOffset(2027, 1, 4, 12, 0, 0, TimeSpan.FromHours(8));
        Task<TodoResponse> Add(Enrollment e, TodoType type, string title, int days) =>
            todos.CreateAsync(e.UserId, new CreateTodoRequest
            {
                Scope = EventScope.Personal, Type = type, Title = title, DueTime = date.AddDays(days),
                LinkedEnrollmentId = e.Id
            }, default);

        await Add(mine, TodoType.Assignment, "微积分习题", 0);
        await Add(mine, TodoType.Assignment, "另一日期的习题", 1);
        await Add(theirs, TodoType.Assignment, "同学的习题", 0);
        await Add(database.Enrollments.Single(), TodoType.Assignment, "建表任务", 1);
        await Add(database.Enrollments.Single(), TodoType.Assignment, "另一日期的任务", 0);
        var paired = await genie.QueryAsync(user.Id, "2027-01-04微积分和2027-01-05数据库分别有什么作业", TZ_CN, default);
        Assert.Contains("《微积分》微积分习题", paired.Answer);
        Assert.Contains("《数据库系统》建表任务", paired.Answer);
        Assert.DoesNotContain("另一日期", paired.Answer);
        Assert.DoesNotContain("同学的", paired.Answer);
        Assert.DoesNotContain("没有截止", paired.Answer);

        await Add(mine, TodoType.Exam, "个人测验", 0);
        await Add(theirs, TodoType.Exam, "同学的测验", 0);
        await CreateExamAsync(db, user.Id, database, "公共测验", date);
        var exams = await genie.QueryAsync(user.Id, "高数和数据库的考试时间", TZ_CN, default);
        Assert.Contains("《微积分》个人测验", exams.Answer);
        Assert.Contains("《数据库系统》公共测验", exams.Answer);
        Assert.DoesNotContain("同学的", exams.Answer);
        Assert.DoesNotContain("暂无", exams.Answer);
    }

    [Fact]
    public async Task Timetable_UsesOwnConfirmedEnrollmentAndCalendarAcrossDates()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var mine = course.Enrollments.Single();
        mine.DisplayName = "关系模型";
        var mate = await TestDb.CreateUserAsync(db, "other@example.com");
        var theirs = new Enrollment { UserId = mate.Id, CourseOfferingId = course.Id, IsConfirmed = true };
        var pending = await TestDb.CreateCourseAsync(db, user.Id, "待确认课程");
        pending.Enrollments.Single().IsConfirmed = false;
        var first = new DateOnly(2027, 1, 4);
        foreach (var entry in new[] { mine, theirs })
            db.TermCalendars.Add(new TermCalendar
            {
                UserId = entry.UserId, AcademicYear = course.AcademicYear, Semester = course.Semester,
                FirstWeekMonday = entry == mine ? first : first.AddDays(-7)
            });
        CourseSchedule Slot(Enrollment e, string room) => new()
        {
            Enrollment = e, Classroom = room, DayOfWeek = 1, StartWeek = 1, EndWeek = 4,
            StartPeriod = 1, EndPeriod = 2, WeekPattern = WeekPattern.Odd
        };
        db.CourseSchedules.AddRange(Slot(mine, "甲教室"), Slot(theirs, "乙教室"),
            Slot(pending.Enrollments.Single(), "待确认教室"));
        await db.SaveChangesAsync();

        var question = "2027-01-04和2027-01-11有什么课";
        var a = await genie.QueryAsync(user.Id, question, TZ_CN, default);
        Assert.Contains("1月4日 周一 第1-2节《关系模型》", a.Answer);
        Assert.Contains("甲教室", a.Answer);
        Assert.DoesNotContain("1月11日 周一", a.Answer);
        Assert.DoesNotContain("乙教室", a.Answer);
        Assert.DoesNotContain("待确认", a.Answer);
        var b = await genie.QueryAsync(mate.Id, question, TZ_CN, default);
        Assert.Contains("1月11日 周一 第1-2节《数据库系统》", b.Answer);
        Assert.Contains("乙教室", b.Answer);
        Assert.DoesNotContain("1月4日 周一", b.Answer);
        Assert.DoesNotContain("甲教室", b.Answer);
        var matcher = new CourseMatcher(db);
        Assert.Empty(await matcher.MatchAsync(user.Id, "待确认课程考试", default));
        Assert.Empty(await matcher.MatchAsync(mate.Id, "关系模型考试", default));
        var week = await genie.QueryAsync(user.Id, "第三教学周关系模型有什么课", TZ_CN, default);
        Assert.Contains("甲教室", week.Answer);
        Assert.DoesNotContain("乙教室", week.Answer);
    }

    [Fact]
    public async Task Location_UsesRequestedDateAndTeachingWeekBeforeSelectingRooms()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var enrollment = course.Enrollments.Single();
        var tomorrow = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(TZ_CN)).Date).AddDays(1);
        var weekday = ((int)tomorrow.DayOfWeek + 6) % 7 + 1;
        db.TermCalendars.Add(new TermCalendar
        {
            UserId = user.Id, AcademicYear = course.AcademicYear, Semester = "1",
            FirstWeekMonday = tomorrow.AddDays(1 - weekday)
        });
        CourseSchedule Slot(int day, int period, WeekPattern pattern, string room) => new()
        {
            Enrollment = enrollment, Classroom = room, DayOfWeek = day, StartWeek = 1, EndWeek = 8,
            StartPeriod = period, EndPeriod = period + 1, WeekPattern = pattern
        };
        var special = Slot(weekday, 5, WeekPattern.Custom, "特殊教室");
        special.CustomWeeks = "3,5";
        db.CourseSchedules.AddRange(Slot(weekday, 1, WeekPattern.Even, "双周教室"),
            Slot(weekday % 7 + 1, 3, WeekPattern.Every, "其他星期教室"), special,
            Slot(weekday, 7, WeekPattern.Odd, "单周教室"));
        await db.SaveChangesAsync();
        await CreateExamAsync(db, user.Id, course, "期末考试", DateTimeOffset.UtcNow.AddDays(10), "考场");

        var reply = await genie.QueryAsync(user.Id, "明天数据库在哪里上课？", TZ_CN, default);
        Assert.Equal(GenieIntent.LocationQuery, reply.Intent);
        Assert.Contains("单周教室", reply.Answer);
        Assert.DoesNotContain("双周教室", reply.Answer);
        Assert.DoesNotContain("特殊教室", reply.Answer);
        Assert.DoesNotContain("其他星期教室", reply.Answer);
        Assert.DoesNotContain("考场", reply.Answer);
        var dayName = "一二三四五六日"[weekday - 1];
        var week = await genie.QueryAsync(user.Id, $"第3教学周周{dayName}数据库在哪个教室？", TZ_CN, default);
        Assert.Contains("特殊教室", week.Answer);
        Assert.DoesNotContain("其他星期教室", week.Answer);
        Assert.DoesNotContain("双周教室", week.Answer);
    }

    [Theory]
    [InlineData("第一学期", "1")]
    [InlineData("1", "第一学期")]
    public async Task PersonalCalendar_NormalizesCourseAndCalendarTerms(string courseTerm, string calendarTerm)
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        course.Semester = courseTerm;
        db.TermCalendars.Add(new TermCalendar
        {
            UserId = user.Id, AcademicYear = course.AcademicYear, Semester = calendarTerm,
            FirstWeekMonday = new DateOnly(2027, 1, 4)
        });
        db.CourseSchedules.Add(new CourseSchedule
        {
            Enrollment = course.Enrollments.Single(), DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 4, WeekPattern = WeekPattern.Even, Classroom = "B202"
        });
        await db.SaveChangesAsync();
        var odd = await genie.QueryAsync(user.Id, "2027-01-04数据库在哪里上课", TZ_CN, default);
        Assert.Contains("没有课", odd.Answer);
        var even = await genie.QueryAsync(user.Id, "2027-01-11数据库在哪里上课", TZ_CN, default);
        Assert.Contains("B202", even.Answer);
        Assert.False(even.HasUnverifiedSource);
        var ddl = await genie.QueryAsync(user.Id, "第2周数据库有什么作业", TZ_CN, default);
        Assert.Contains("1月11日", ddl.Answer);
    }

    [Theory]
    [InlineData("周三到周五", "345")]
    [InlineData("周三至周五", "345")]
    [InlineData("周三和周五", "35")]
    [InlineData("周四", "4")]
    [InlineData("", "3456")]
    public async Task TeachingWeek_TimetableAndAssignmentsUseSameWeekdays(string weekdays, string expected)
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var enrollment = course.Enrollments.Single();
        var monday = new DateOnly(2027, 1, 4);
        db.TermCalendars.Add(new TermCalendar
        {
            UserId = user.Id, AcademicYear = course.AcademicYear, Semester = course.Semester,
            FirstWeekMonday = monday
        });
        var todos = new TodoService(db, new ReminderPlanner(db));
        for (var day = 3; day <= 6; day++)
        {
            db.CourseSchedules.Add(new CourseSchedule
            {
                Enrollment = enrollment, DayOfWeek = day, StartPeriod = 1, EndPeriod = 2,
                StartWeek = 1, EndWeek = 4, WeekPattern = WeekPattern.Even, Classroom = $"B20{day}"
            });
            await db.SaveChangesAsync();
            var midnight = monday.AddDays(7 + day - 1).ToDateTime(TimeOnly.MinValue);
            await todos.CreateAsync(user.Id, new CreateTodoRequest
            {
                Scope = EventScope.Personal, Type = TodoType.Assignment, Title = $"习题{day}",
                DueTime = new DateTimeOffset(midnight, TimeSpan.FromHours(8)), LinkedEnrollmentId = enrollment.Id
            }, default);
        }

        var timetable = await genie.QueryAsync(user.Id, $"第2教学周{weekdays}有什么课", TZ_CN, default);
        var ddl = await genie.QueryAsync(user.Id, $"第2教学周{weekdays}有什么作业", TZ_CN, default);
        for (var day = 3; day <= 6; day++)
        {
            Assert.Equal(expected.Contains(day.ToString()), timetable.Answer.Contains($"B20{day}"));
            Assert.Equal(expected.Contains(day.ToString()), ddl.Answer.Contains($"习题{day}"));
        }
    }

    [Fact]
    public async Task TeachingWeekDdl_DefaultCalendarIsNotAnAnchor()
    {
        var (db, genie, user, course) = CreateUserWithCourse("数据库系统");
        var term = new TermCalendar { UserId = user.Id, AcademicYear = course.AcademicYear,
            Semester = course.Semester, ScheduleRevision = 2 };
        db.TermCalendars.Add(term);
        await db.SaveChangesAsync();
        var question = "第3教学周数据库有什么作业";
        var missing = await genie.QueryAsync(user.Id, question, TZ_CN, default);
        Assert.Contains("无法确认", missing.Answer);
        term.FirstWeekMonday = new DateOnly(2027, 1, 4);
        await db.SaveChangesAsync();
        var todos = new TodoService(db, new ReminderPlanner(db));
        await todos.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Assignment, Title = "索引练习", Scope = EventScope.Personal,
            LinkedEnrollmentId = course.Enrollments.Single().Id,
            DueTime = new DateTimeOffset(2027, 1, 19, 9, 0, 0, TimeSpan.FromHours(8))
        }, default);
        Assert.Contains("索引练习", (await genie.QueryAsync(user.Id, question, TZ_CN, default)).Answer);
    }

    [Theory]
    [InlineData(2027, 1, 5)]
    [InlineData(9999, 12, 27)]
    public async Task CalendarImport_RejectsInvalidTermStartBeforeWriting(int year, int month, int day)
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "invalid-term@example.com");
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var request = new IcsImportConfirmRequest
        {
            Source = "ics",
            FirstWeekMonday = new DateOnly(year, month, day),
            Courses = new()
            {
                new IcsCourseDraft("数据库系统", "DB202", null, "2026-2027", "1",
                    new[] { new IcsScheduleDraft(1, 1, 2, 1, 8, WeekPattern.Every, null, "B413") },
                    Array.Empty<string>())
            }
        };
        var error = await Assert.ThrowsAsync<Common.DomainException>(() =>
            courses.ConfirmIcsImportAsync(user.Id, request, default));
        Assert.Contains("周一", error.Message);
        Assert.Empty(await db.TermCalendars.ToListAsync());
        Assert.Empty(await db.Enrollments.ToListAsync());
    }
}
