using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Genie.Api.Controllers;
using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using System.Diagnostics;
using Xunit.Abstractions;
using Genie.Api.Services.Genie;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 方案第七步「概念问答（RAG + 置信度）」验收测试：
/// 检索板块 QnA 内容 → 加权置信度（权重来自配置）→ 达阈值带引用回答，不足拒答并推荐提问对象。
/// 当前回答生成为 L1 抽取式（不调用大模型）。
/// </summary>
public class GenieConceptQaTests(ITestOutputHelper outputLog)
{
    private const string ComplexQuestion = "明天软件工程这门安排在几点钟碰头上课呀？";
    private const int TZ_CN = 480;

    private const string QuestionWithCourse = "软件工程里什么是依赖倒置原则";
    private const string QuestionWithoutCourse = "什么是依赖倒置原则";

    private static readonly string[] RelevantPostTitles =
    {
        "依赖倒置原则是什么",
        "依赖倒置原则的理解",
        "SOLID原则之依赖倒置"
    };

    private static readonly string[] RelevantPostContents =
    {
        "依赖倒置原则要求高层模块不依赖低层模块，两者都应依赖抽象接口。依赖倒置原则是SOLID设计原则之一，可以降低耦合。",
        "依赖倒置原则指抽象不应该依赖细节，细节应该依赖抽象。理解依赖倒置原则可以从控制反转和依赖注入入手。",
        "依赖倒置原则强调面向接口编程而不是面向实现编程。依赖倒置原则与开闭原则共同提升系统可维护性。"
    };

    private static async Task<(GenieDbContext Db, GenieQueryService Genie, User User, Guid BoardId)>
        CreateUserWithBoardAndPostsAsync(string courseName, int relevantPostCount)
    {
        var (db, genie, _) = GenieTestFactory.Create();
        var user = await TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, courseName);
        var boardId = (await db.CourseBoards.SingleAsync(board => board.CourseOfferingId == course.Id)).Id;

        for (var i = 0; i < relevantPostCount; i++)
        {
            db.Posts.Add(new Post
            {
                BoardId = boardId,
                AuthorId = user.Id,
                Title = RelevantPostTitles[i],
                Content = RelevantPostContents[i],
                Zone = PostZone.QnA
            });
        }
        await db.SaveChangesAsync();
        return (db, genie, user, boardId);
    }

    private static async Task SeedScheduleAsync(GenieDbContext db, User user)
    {
        var sql = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        var math = await TestDb.CreateCourseAsync(db, user.Id, "高等数学");
        var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8));
        var tomorrow = DateOnly.FromDateTime(now.Date).AddDays(1);
        var day = ((int)tomorrow.DayOfWeek + 6) % 7 + 1;
        db.TermCalendars.Add(new TermCalendar { UserId = user.Id, AcademicYear = sql.AcademicYear,
            Semester = "1", FirstWeekMonday = tomorrow.AddDays(1 - day) });
        foreach (var (course, weekday, room, pattern) in new[]
        {
            (sql, day, "A101", WeekPattern.Odd), (sql, day, "B202", WeekPattern.Even),
            (math, day % 7 + 1, "C303", WeekPattern.Every)
        })
            db.CourseSchedules.Add(new CourseSchedule { Enrollment = course.Enrollments.Single(),
                DayOfWeek = weekday, StartPeriod = 1, EndPeriod = 2, StartWeek = 1, EndWeek = 16,
                Classroom = room, WeekPattern = pattern });
        await db.SaveChangesAsync();
        var todo = new TodoService(db, new ReminderPlanner(db));
        foreach (var c in new[] { math, sql })
        foreach (var n in new[] { 1, 2 })
            await todo.CreateAsync(user.Id, TestDb.CourseEventRequest(TodoType.Assignment,
                c.Name + n, c.Id, dueTime: now.AddDays(n)), default);
        await todo.CreateAsync(user.Id, new Genie.Api.DTOs.Events.CreateTodoRequest
        {
            Type = TodoType.Exam, Scope = EventScope.Course, Title = "期末考试",
            CourseOfferingId = sql.Id, StartTime = now.AddDays(10), Location = "D404"
        }, default);
    }

    private static readonly (string Question, GenieIntent Intent, string Expected)[] Routine =
    [
        ("明天有啥课", GenieIntent.NextClass, "A101"),
        ("明天数据库在哪里上课？", GenieIntent.LocationQuery, "A101"),
        ("明天和后天有什么课", GenieIntent.NextClass, "C303"),
        ("明天操作系统有课吗", GenieIntent.NextClass, "未匹配"),
        ("明天高数和后天数据库，分别有什么作业", GenieIntent.UpcomingDDL, "数据库系统2"),
        ("数据库考试什么时候", GenieIntent.ExamQuery, "D404"),
        ("明天可以退课吗", GenieIntent.Unknown, "换个说法"),
        ("明天要去听哪几门？", GenieIntent.NextClass, "A101"),
        ("明儿我要去哪间教室听数据库？", GenieIntent.LocationQuery, "A101"),
        ("数据库哪天开考", GenieIntent.ExamQuery, "D404"),
        ("明天有哪些东西得交？", GenieIntent.UpcomingDDL, "高等数学1")
    ];

    private async Task CheckRoutineAsync(GenieQueryService service, User user)
    {
        foreach (var (question, intent, expected) in Routine)
        {
            var timer = Stopwatch.StartNew();
            var result = await service.QueryAsync(user.Id, question, TZ_CN, default);
            outputLog.WriteLine($"{timer.Elapsed.TotalMilliseconds:F2} ms {question} {result.Answer}");
            Assert.Equal(intent, result.Intent);
            Assert.Contains(expected, result.Answer);
            Assert.DoesNotContain("B202", result.Answer);
            if (expected is "A101" or "C303")
                Assert.Contains("08:00–09:35", result.Answer);
            if (intent == GenieIntent.LocationQuery) Assert.DoesNotContain("D404", result.Answer);
            if (intent == GenieIntent.UpcomingDDL)
            {
                Assert.Contains("高等数学1", result.Answer);
                Assert.DoesNotContain("高等数学2", result.Answer);
                Assert.Contains(question.Contains("后天") ? "数据库系统2" : "数据库系统1", result.Answer);
            }
        }
    }

    [Fact]
    public async Task RoutineQuestions_ResolveLocallyWithTimesAndNoQuota()
    {
        var (db, local, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        await using var database = db;
        await SeedScheduleAsync(db, user);
        using var mock = new ModelStub { Output = "offline" };
        var service = await WithCustomModelAsync(db, user, mock);
        foreach (var item in Routine) await local.QueryAsync(user.Id, item.Question, TZ_CN, default);
        await CheckRoutineAsync(service, user);
        var count = await service.QueryAsync(user.Id, "明天几节课", TZ_CN, default);
        Assert.Contains("2 节课", count.Answer);
        Assert.Equal(0, mock.Calls);
        Assert.Equal(0, (await db.Users.AsNoTracking().SingleAsync()).AiDailyQuotaUsed);
    }

    [Theory]
    [InlineData("明天有早八吗", "A101", "C505")]
    [InlineData("明天第2节在哪", "A101", "C505")]
    [InlineData("明天第五节上什么课", "C505", "A101")]
    [InlineData("明天第3节有课吗", "第3节没有课", "A101")]
    [InlineData("明天第99节有课吗", "请指定", "A101")]
    public async Task SpecificPeriods_FilterByOverlap(string question, string expected, string excluded)
    {
        var (db, genie, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        await SeedScheduleAsync(db, user);
        var first = await db.CourseSchedules.SingleAsync(s => s.Classroom == "A101");
        db.CourseSchedules.Add(new CourseSchedule { EnrollmentId = first.EnrollmentId,
            DayOfWeek = first.DayOfWeek, StartPeriod = 5, EndPeriod = 6, StartWeek = 1, EndWeek = 16, Classroom = "C505" });
        await db.SaveChangesAsync();
        var reply = await genie.QueryAsync(user.Id, question, TZ_CN, default);
        Assert.Contains(expected, reply.Answer);
        Assert.DoesNotContain(excluded, reply.Answer);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StructuredPlan_PreservesOriginalPairs(bool swap)
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        await SeedScheduleAsync(db, user);
        using var mock = new ModelStub { Output = JsonSerializer.Serialize(new
        {
            intent = "UpcomingDDL", @event = "Assignment", scopes = new[]
            {
                new { course = "高数", date = swap ? "后天" : "明天" },
                new { course = "数据库", date = swap ? "明天" : "后天" }
            }
        }) };
        var service = await WithCustomModelAsync(db, user, mock);
        var reply = await service.QueryAsync(user.Id, "明天高数和后天数据库，分别有哪些要上缴的练习？", TZ_CN, default);
        Assert.Equal(1, mock.Calls);
        if (swap) Assert.Equal(GenieIntent.Unknown, reply.Intent);
        else
        {
            Assert.Contains("高等数学1", reply.Answer);
            Assert.Contains("数据库系统2", reply.Answer);
            Assert.DoesNotContain("高等数学2", reply.Answer);
            Assert.DoesNotContain("数据库系统1", reply.Answer);
        }
    }

    [Theory]
    [InlineData("后天", "数据库")]
    [InlineData("明天", "高数")]
    [InlineData("明天", null)]
    public async Task PlanCannotInventOrDropCourseAndDate(string date, string? course)
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        await SeedScheduleAsync(db, user);
        using var mock = new ModelStub { Output = JsonSerializer.Serialize(new
            { intent = "LocationQuery", @event = "Class", scopes = new[] { new { date, course } } }) };
        var service = await WithCustomModelAsync(db, user, mock);
        var result = await service.QueryAsync(user.Id, "明天数据库往哪个屋子跑？", TZ_CN, default);
        Assert.Equal(1, mock.Calls);
        Assert.Equal(GenieIntent.Unknown, result.Intent);
        Assert.False((await db.QueryLogs.SingleAsync()).UsedModel);
    }

    private sealed class ModelStub : HttpMessageHandler, IHttpClientFactory
    {
        public string Output { get; set; } = "";
        public int Calls { get; private set; }
        public string? LastSystem { get; private set; }
        public void Reset() { Calls = 0; LastSystem = null; }
        public HttpClient CreateClient(string name) => new(this, false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var payload = body.RootElement;
            // 保存凭据前的连通性验证固定只生成 4 个 tokens，不计入问答调用。
            var probe = payload.GetProperty("max_tokens").GetInt32() == 4;
            if (!probe)
            {
                Calls++;
                LastSystem = payload.GetProperty("messages")[0].GetProperty("content").GetString();
            }
            Assert.Equal("https://example.org/v1/chat/completions", request.RequestUri!.ToString());
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("fake-secret", request.Headers.Authorization.Parameter);
            Assert.Equal("custom-model", payload.GetProperty("model").GetString());
            if (!probe && Output == "offline") throw new HttpRequestException("offline");
            var content = probe ? "OK" : Output;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { choices = new[] { new { finish_reason = "stop", message = new { content } } } })
            };
        }
    }

    private sealed class SchoolStub : HttpMessageHandler, IHttpClientFactory
    {
        public int Calls { get; private set; }
        public HttpClient CreateClient(string name) => new(this, false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("https://school.example/v1/chat/completions", request.RequestUri!.ToString());
            Assert.Equal("Bearer school-key", request.Headers.Authorization?.ToString());
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("school-model", body.RootElement.GetProperty("model").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    choices = new[]
                    {
                        new { finish_reason = "stop", message = new { content = """{"intent":"NextClass","event":"Class","scopes":[{"course":"软件工程","date":"明天"}]}""" } }
                    }
                })
            };
        }
    }

    private sealed class ProjectClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // 用与论坛回复相同的模型设置构造 Genie（自备 API 分支）；credential=false 模拟已选 Custom 但没保存凭据。
    private static async Task<GenieQueryService> WithCustomModelAsync(GenieDbContext db, User user,
        ModelStub handler, TimeProvider? clock = null, bool credential = true)
    {
        var custom = new CustomAiClient(handler);
        var credentials = new AiCredentials(db, new EphemeralDataProtectionProvider(), custom);
        if (credential)
        {
            var error = await credentials.SaveAsync(user.Id, new AiCredentialRequest
            {
                BaseUrl = "https://example.org/v1", Model = "custom-model", ApiKey = "fake-secret"
            }, default);
            Assert.Null(error);
        }
        user.AiProvider = AiProvider.Custom;
        await db.SaveChangesAsync();
        handler.Reset();
        var config = GenieTestFactory.Configuration();
        var model = new GenieChatModelClient(db, credentials, custom, config,
            clock ?? new ProjectClock(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero)),
            NullLogger<GenieChatModelClient>.Instance);
        return Build(db, config, model);
    }

    // 学校模型分支：与论坛回复共用同一个 GenieModelClient 配置。
    private static GenieQueryService WithSchoolModel(GenieDbContext db, IHttpClientFactory schoolClients)
    {
        var config = GenieTestFactory.Configuration(new() { ["Genie:Model:EnableChat"] = "true" });
        var custom = new CustomAiClient(new ModelStub());
        var credentials = new AiCredentials(db, new EphemeralDataProtectionProvider(), custom);
        var school = new GenieModelClient(schoolClients, new GenieModelOptions
        {
            Provider = "DashScope", BaseUrl = "https://school.example/v1", AuthMode = "Bearer",
            ApiKey = "school-key", ChatDeployment = "school-model"
        });
        var model = new GenieChatModelClient(db, credentials, custom, config, TimeProvider.System,
            NullLogger<GenieChatModelClient>.Instance, school);
        return Build(db, config, model);
    }

    private static GenieQueryService Build(GenieDbContext db, IConfiguration config, GenieChatModelClient model)
    {
        var matcher = new CourseMatcher(db);
        var concept = new ConceptQaService(matcher, new KeywordConceptRetriever(db), new WeightedConfidenceCalculator(config),
            new ExtractiveAnswerGenerator(), config, model);
        return new GenieQueryService(db, new RuleBasedGenieIntentClassifier(), matcher, concept, model);
    }

    [Fact]
    public async Task SharedProvider_UsesOnlyIntentForFacts_AndValidatedSourcesForConcepts()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        await using var database = db;
        using var mock = new ModelStub { Output = """{"intent":"NextClass","event":"Class","scopes":[{"course":"软件工程","date":"明天"}],"answer":"编造的教室"}""" };
        var genie = await WithCustomModelAsync(db, user, mock);
        var result = await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        Assert.Equal(GenieIntent.NextClass, result.Intent);
        Assert.DoesNotContain("编造的教室", result.Answer);
        mock.Output = """{"answer":"来自模型的解释","citations":[1,3]}""";
        var concept = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, default);
        Assert.Contains("来自模型的解释", concept.Answer);
        Assert.Equal(2, concept.Sources.Count);
        Assert.All(concept.Sources, s => Assert.StartsWith("/api/posts/", s.SourceUrl));
        // Genie 问答与论坛回复共用模型，但使用面向直接提问的提示词。
        Assert.Contains("直接回答", mock.LastSystem);
        Assert.NotEqual(ExternalGenieAnswerGenerator.Instructions, mock.LastSystem);
        Assert.Equal(2, await db.QueryLogs.CountAsync(l => l.UsedModel));
        Assert.Equal(2, mock.Calls);
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("garbage")]
    public async Task CustomModel_InvalidResponseUsesLocalAnswers(string output)
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        await using var database = db;
        using var mock = new ModelStub { Output = output };
        var genie = await WithCustomModelAsync(db, user, mock);
        Assert.Equal(GenieIntent.NextClass, (await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default)).Intent);
        Assert.Contains("同学分享", (await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, default)).Answer);
        Assert.False(await db.QueryLogs.AnyAsync(l => l.UsedModel));
    }

    // 概念回答只接受至少两条经过编号校验的引用，越界引用会让整次回答退回本地抽取。
    [Fact]
    public async Task CustomModel_InvalidConceptCitations_UsesLocalExtractiveAnswer()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        await using var database = db;
        using var mock = new ModelStub { Output = """{"answer":"来自模型的解释","citations":[1,99]}""" };
        var genie = await WithCustomModelAsync(db, user, mock);
        var response = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, default);
        Assert.Contains("同学分享", response.Answer);
        Assert.NotEmpty(response.Sources);
        Assert.False((await db.QueryLogs.SingleAsync()).UsedModel);
    }

    // 个人数据问题本地查库，不消耗模型额度。
    [Fact]
    public async Task MyPostCount_AnswersLocally()
    {
        var (db, genie, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        await using var database = db;

        var response = await genie.QueryAsync(user.Id, "我发多少帖子了？", TZ_CN, default);

        Assert.Equal(GenieIntent.MyPostCountQuery, response.Intent);
        Assert.Equal(GenieAnswerType.Structured, response.AnswerType);
        Assert.Contains("3 篇帖子", response.Answer);
        Assert.DoesNotContain("未识别", response.Answer);
        Assert.False((await db.QueryLogs.SingleAsync()).UsedModel);
    }

    // 意图和模型都无法归入校园查询时，用同一模型给出通用回答，并标记为使用模型。
    [Fact]
    public async Task UnknownQuestion_FallsBackToGeneralModelAnswer()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        using var mock = new ModelStub { Output = """{"answer":"今天多云，出门记得带伞。"}""" };
        var genie = await WithCustomModelAsync(db, user, mock);

        var result = await genie.QueryAsync(user.Id, "今天天气怎么样", TZ_CN, default);

        Assert.Equal(GenieIntent.Unknown, result.Intent);
        Assert.Equal(GenieAnswerType.General, result.AnswerType);
        Assert.Contains("今天多云", result.Answer);
        Assert.Contains("不在已接入", mock.LastSystem);
        Assert.Equal(2, mock.Calls); // 一次意图解析 + 一次通用回答
        var log = await db.QueryLogs.SingleAsync();
        Assert.True(log.UsedModel);
        Assert.True(log.WasSuccessful);
        Assert.Equal(2, (await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).AiDailyQuotaUsed);
    }

    [Fact]
    public async Task CustomModel_NoEvidenceOrQuotaOrCredential_SkipsExternalRequests()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        using var mock = new ModelStub();
        var genie = await WithCustomModelAsync(db, user, mock);
        // 没有证据的概念问题直接拒答，不调用模型。
        await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, default);
        // 已选自备 API 但没有保存凭据。
        var other = await TestDb.CreateUserAsync(db, "no-key@test.com");
        await (await WithCustomModelAsync(db, other, mock, credential: false))
            .QueryAsync(other.Id, ComplexQuestion, TZ_CN, default);
        // 当日额度用完后不再外呼。
        user.AiDailyQuotaDate = new DateOnly(2026, 12, 19);
        user.AiDailyQuotaUsed = 50;
        await db.SaveChangesAsync();
        await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        Assert.Equal(0, mock.Calls);
    }

    // Genie 每次实际模型调用与论坛回复共用每用户每天 50 次额度。
    [Fact]
    public async Task CustomModel_EachCallSharesForumDailyQuota()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        using var mock = new ModelStub { Output = """{"intent":"NextClass","event":"Class","scopes":[{"course":"软件工程","date":"明天"}]}""" };
        var genie = await WithCustomModelAsync(db, user, mock);
        await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        var afterFirst = await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        Assert.Equal(1, afterFirst.AiDailyQuotaUsed);
        await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        Assert.Equal(2, (await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).AiDailyQuotaUsed);
        Assert.Equal(2, mock.Calls);
    }

    // 选择学校模型时走与论坛回复相同的 GenieModelClient 配置。
    [Fact]
    public async Task SchoolProvider_RoutesGenieToSchoolModel()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        using var school = new SchoolStub();
        var genie = WithSchoolModel(db, school);

        var result = await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);

        Assert.Equal(GenieIntent.NextClass, result.Intent);
        Assert.Equal(1, school.Calls);
        Assert.Equal(1, (await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).AiDailyQuotaUsed);
        Assert.True((await db.QueryLogs.SingleAsync()).UsedModel);
    }

    // 1) 检索充分：3 条高相关帖子 → 带引用回答，置信度 ≥ 阈值
    [Fact]
    public async Task SufficientContext_AnswersWithCitations()
    {
        var (db, genie, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);

        var response = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, CancellationToken.None);

        Assert.Equal(GenieAnswerType.Concept, response.AnswerType);
        Assert.Equal(GenieIntent.ConceptQuery, response.Intent);
        Assert.NotNull(response.Confidence);
        Assert.True(response.Confidence >= 0.7, $"置信度应达到阈值：{response.Confidence}");
        Assert.Contains("依赖倒置原则", response.Answer);
        Assert.Contains("依赖倒置原则是什么", response.Answer); // 引用帖子标题
        Assert.Contains("同学分享", response.Answer); // 建议性回答声明
        Assert.NotEmpty(response.Sources);
        Assert.True(response.HasUnverifiedSource); // 板块内容属于未确认来源

        var log = await db.QueryLogs.SingleAsync();
        Assert.True(log.WasSuccessful);
        Assert.Equal(response.Confidence, log.Confidence);
        Assert.False(log.UsedModel); // L1 抽取式，未调用大模型
        Assert.Contains("学习交流区", log.References);
    }

    // 2) 无相关内容 → 拒答并推荐提问对象，记录低置信度
    [Fact]
    public async Task NoRelevantContent_RefusesWithSuggestion()
    {
        var (db, genie, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);

        var response = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, CancellationToken.None);

        Assert.Equal(GenieAnswerType.Concept, response.AnswerType);
        Assert.Contains("还没有找到足够的课程资料", response.Answer);
        Assert.Contains("《软件工程》标签", response.Answer); // 推荐提问对象
        Assert.Empty(response.Sources);

        var log = await db.QueryLogs.SingleAsync();
        Assert.False(log.WasSuccessful);
        Assert.True(log.Confidence < 0.7, $"拒答时置信度应低于阈值：{log.Confidence}");
    }

    // 3) 单条帖子：覆盖度与一致性不足 → 拒答
    [Fact]
    public async Task SinglePost_RefusesForInsufficientEvidence()
    {
        var (db, genie, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 1);

        var response = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, CancellationToken.None);

        Assert.Contains("还没有找到足够的课程资料", response.Answer);
        Assert.False((await db.QueryLogs.SingleAsync()).WasSuccessful);
    }

    // 4) 问题未提及课程 → 课程匹配度为 0，检索全部板块后仍拒答
    [Fact]
    public async Task QuestionWithoutCourseName_Refuses()
    {
        var (db, genie, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);

        var response = await genie.QueryAsync(user.Id, QuestionWithoutCourse, TZ_CN, CancellationToken.None);

        Assert.Contains("还没有找到足够的课程资料", response.Answer);
        Assert.False((await db.QueryLogs.SingleAsync()).WasSuccessful);
    }

    // 5) 无关内容：检索不到任何相关帖子 → 拒答
    [Fact]
    public async Task IrrelevantPosts_Refuses()
    {
        var (db, genie, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        // 用无关内容覆盖原帖（模拟板块里只有其他主题）
        foreach (var post in await db.Posts.ToListAsync())
        {
            post.Title = "数据库范式讨论";
            post.Content = "第三范式要求消除传递依赖，第二范式要求消除部分依赖，第一范式要求属性原子性。";
        }
        await db.SaveChangesAsync();

        var response = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, CancellationToken.None);

        Assert.Contains("还没有找到足够的课程资料", response.Answer);
        Assert.False((await db.QueryLogs.SingleAsync()).WasSuccessful);
    }

    // 6) 阈值来自配置：调低阈值后单条帖子即可回答
    [Fact]
    public async Task LowerThreshold_FromConfig_AllowsAnswer()
    {
        var (db, genie, _) = GenieTestFactory.Create(new Dictionary<string, string?>
        {
            ["Genie:ConceptThreshold"] = "0.5"
        });
        var user = await TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "软件工程");
        var boardId = (await db.CourseBoards.SingleAsync(board => board.CourseOfferingId == course.Id)).Id;
        db.Posts.Add(new Post
        {
            BoardId = boardId, AuthorId = user.Id, Title = RelevantPostTitles[0],
            Content = RelevantPostContents[0], Zone = PostZone.QnA
        });
        await db.SaveChangesAsync();

        var response = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, CancellationToken.None);

        Assert.Contains("依赖倒置原则", response.Answer);
        Assert.True((await db.QueryLogs.SingleAsync()).WasSuccessful);
    }

    // 7) 置信度计算器：覆盖度、一致性、权重归一化
    [Fact]
    public void ConfidenceCalculator_FactorsAndWeightNormalization()
    {
        var config = GenieTestFactory.Configuration(new Dictionary<string, string?>
        {
            ["Genie:ConceptWeights:CourseMatch"] = "0.5",
            ["Genie:ConceptWeights:RetrievalRelevance"] = "0.5",
            ["Genie:ConceptWeights:SourceCoverage"] = "0.5",
            ["Genie:ConceptWeights:SourceFreshness"] = "0.5",
            ["Genie:ConceptWeights:SourceAgreement"] = "0.5"
        });
        var calculator = new WeightedConfidenceCalculator(config);
        var now = DateTime.Now;
        var post = (string title, string content, double relevance) => new RetrievedPost(
            Guid.NewGuid(), "软件工程", title, content, "同学", now, relevance);

        // 权重 0.5 × 5 → 归一化后各 0.2
        var noPosts = calculator.Calculate("问题", Array.Empty<RetrievedPost>(), true);
        Assert.Equal(0.2, noPosts.Total, 4); // 仅课程匹配 1 × 0.2

        // 单条帖子：覆盖度 1/3、一致性 0
        var one = calculator.Calculate("问题", new[]
            { post("标题", "内容", 1.0) }, true);
        Assert.Equal(1.0 / 3.0, one.SourceCoverage, 4);
        Assert.Equal(0.0, one.SourceAgreement, 4);

        // 三条帖子：覆盖度 1.0、相关性取最高
        var three = calculator.Calculate("问题", new[]
        {
            post("t1", "c1", 0.6),
            post("t2", "c2", 1.0),
            post("t3", "c3", 0.8)
        }, true);
        Assert.Equal(1.0, three.SourceCoverage, 4);
        Assert.Equal(1.0, three.RetrievalRelevance, 4);

        // 无课程匹配时课程匹配度 0
        var noCourse = calculator.Calculate("问题", new[] { post("t", "c", 1.0) }, false);
        Assert.Equal(0.0, noCourse.CourseMatch, 4);
    }

    // 8) 新鲜度衰减：很久以前的帖子降低置信度
    [Fact]
    public void ConfidenceCalculator_FreshnessDecaysWithAge()
    {
        var calculator = new WeightedConfidenceCalculator(GenieTestFactory.Configuration());
        var oldPost = new RetrievedPost(Guid.NewGuid(), "软件工程", "旧帖", "旧内容", "同学",
            DateTime.Now.AddDays(-360), 1.0);

        var breakdown = calculator.Calculate("问题", new[] { oldPost }, true);

        Assert.True(breakdown.SourceFreshness < 0.5, $"一年前的帖子新鲜度应明显衰减：{breakdown.SourceFreshness}");
    }
}
