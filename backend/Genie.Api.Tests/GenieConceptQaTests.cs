using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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

    // 只有显式开启时才调用收费 API，使用独立内存库的合成材料。
    private sealed class LiveDeepSeekFactAttribute : FactAttribute
    {
        public LiveDeepSeekFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("GENIE_TEST_DEEPSEEK") != "1")
                Skip = "需要显式启用 DeepSeek 官方 API 联调";
        }
    }

    [LiveDeepSeekFact]
    public async Task DeepSeek_LiveSyntheticQueries()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        await using var database = db;
        var key = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
        Assert.False(string.IsNullOrWhiteSpace(key));
        var services = new ServiceCollection();
        services.AddHttpClient(DeepSeekQueryClient.ClientName).RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        await using var provider = services.BuildServiceProvider();
        var genie = WithModel(db, provider.GetRequiredService<IHttpClientFactory>(), key, TimeProvider.System);
        await SeedScheduleAsync(db, user);
        foreach (var item in Routine) await genie.QueryAsync(user.Id, item.Question, TZ_CN, default);
        await CheckRoutineAsync(genie, user);
        Assert.Equal(0, (await db.Users.AsNoTracking().SingleAsync()).AiDailyQuotaUsed);
        foreach (var question in new[] { QuestionWithCourse, "软件工程里依赖倒置原则怎么理解", "什么是量子隧穿" })
        {
            var timer = Stopwatch.StartNew();
            var response = await genie.QueryAsync(user.Id, question, TZ_CN, default);
            outputLog.WriteLine($"{timer.Elapsed.TotalMilliseconds:F2} ms {question} {response.Answer}");
            if (question.Contains("量子")) Assert.Empty(response.Sources);
            else Assert.True(response.Sources.Count >= 2);
        }
        Assert.Equal(2, await db.QueryLogs.CountAsync(l => l.UsedModel));
        var schedule = await genie.QueryAsync(user.Id, "明天数据库这门安排在几点钟碰头上课呀？", TZ_CN, default);
        Assert.Equal(GenieIntent.NextClass, schedule.Intent);
        Assert.Contains("A101", schedule.Answer);
        Assert.Equal(3, await db.QueryLogs.CountAsync(l => l.UsedModel));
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
        var service = WithModel(db, mock, "fake-secret");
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
        var service = WithModel(db, mock, "fake-secret");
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
        var service = WithModel(db, mock, "fake-secret");
        var result = await service.QueryAsync(user.Id, "明天数据库往哪个屋子跑？", TZ_CN, default);
        Assert.Equal(1, mock.Calls);
        Assert.Equal(GenieIntent.Unknown, result.Intent);
        Assert.False((await db.QueryLogs.SingleAsync()).UsedModel);
    }

    private sealed class ModelStub : HttpMessageHandler, IHttpClientFactory
    {
        public string Output { get; set; } = "";
        public int Calls { get; private set; }
        public HttpClient CreateClient(string name) => new(this, false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("https://api.deepseek.com/chat/completions", request.RequestUri!.ToString());
            Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
            Assert.Equal("fake-secret", request.Headers.Authorization.Parameter);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("deepseek-flash", body.RootElement.GetProperty("model").GetString());
            Assert.Equal("disabled", body.RootElement.GetProperty("thinking").GetProperty("type").GetString());
            if (Output == "offline") throw new HttpRequestException("offline");
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { usage = new { prompt_tokens = 100, completion_tokens = 10 }, choices = new[] { new { finish_reason = "stop", message = new { content = Output } } } })
            };
        }
    }

    private sealed class ProjectClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static GenieQueryService WithModel(GenieDbContext db, IHttpClientFactory clients, string key, TimeProvider? clock = null)
    {
        var config = GenieTestFactory.Configuration(new() { ["DEEPSEEK_API_KEY"] = key });
        var model = new DeepSeekQueryClient(clients, config, db, clock ?? new ProjectClock(new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero)), NullLogger<DeepSeekQueryClient>.Instance);
        var matcher = new CourseMatcher(db);
        var concept = new ConceptQaService(matcher, new KeywordConceptRetriever(db), new WeightedConfidenceCalculator(config),
            new ExtractiveAnswerGenerator(), config, model);
        return new GenieQueryService(db, new RuleBasedGenieIntentClassifier(), matcher, concept, model);
    }

    [Fact]
    public async Task DeepSeek_UsesOnlyIntentForFacts_AndValidatedSourcesForConcepts()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        await using var database = db;
        using var mock = new ModelStub { Output = """{"intent":"NextClass","event":"Class","scopes":[{"course":"软件工程","date":"明天"}],"answer":"编造的教室"}""" };
        var genie = WithModel(db, mock, "fake-secret");
        var result = await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        Assert.Equal(GenieIntent.NextClass, result.Intent);
        Assert.DoesNotContain("编造的教室", result.Answer);
        mock.Output = """{"answer":"来自模型的解释","citations":[1,3]}""";
        var concept = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, default);
        Assert.Contains("来自模型的解释", concept.Answer);
        Assert.Equal(2, concept.Sources.Count);
        Assert.All(concept.Sources, s => Assert.StartsWith("/api/posts/", s.SourceUrl));
        Assert.Equal(2, await db.QueryLogs.CountAsync(l => l.UsedModel));
        Assert.Equal(2, mock.Calls);
    }

    [Theory]
    [InlineData("offline")]
    [InlineData("garbage")]
    [InlineData("{\"intent\":\"123\",\"answer\":\"invalid\",\"citations\":[1,99]}")]
    public async Task DeepSeek_InvalidResponseUsesLocalAnswers(string output)
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 3);
        await using var database = db;
        using var mock = new ModelStub { Output = output };
        var genie = WithModel(db, mock, "fake-secret");
        Assert.Equal(GenieIntent.NextClass, (await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default)).Intent);
        Assert.Contains("同学分享", (await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, default)).Answer);
        Assert.False(await db.QueryLogs.AnyAsync(l => l.UsedModel));
    }

    [Fact]
    public async Task DeepSeek_NoEvidenceOrQuotaOrKey_SkipsExternalRequests()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        using var mock = new ModelStub();
        var genie = WithModel(db, mock, "fake-secret");
        await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, default);
        await WithModel(db, mock, "").QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        user.AiDailyQuotaDate = new DateOnly(2026, 12, 19);
        user.AiDailyQuotaUsed = 50;
        await db.SaveChangesAsync();
        await genie.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        Assert.Equal(0, mock.Calls);
    }

    [Fact]
    public async Task DeepSeek_StopsAtBeijingMidnight_AndSharesTenYuanAcrossUsers()
    {
        var (db, _, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);
        await using var database = db;
        var other = await TestDb.CreateUserAsync(db, "budget@test.com");
        using var mock = new ModelStub { Output = """{"intent":"NextClass","event":"Class","scopes":[{"course":"软件工程","date":"明天"}]}""" };
        var end = new DateTimeOffset(2027, 1, 20, 16, 0, 0, TimeSpan.Zero);
        var before = WithModel(db, mock, "fake-secret", new ProjectClock(end.AddSeconds(-1)));
        await before.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        Assert.Equal(280, (await db.DeepSeekBudgets.AsNoTracking().SingleAsync()).ReservedMicroYuan);
        var expired = WithModel(db, mock, "fake-secret", new ProjectClock(end));
        await expired.QueryAsync(user.Id, ComplexQuestion, TZ_CN, default);
        await db.DeepSeekBudgets.ExecuteUpdateAsync(s => s.SetProperty(b => b.ReservedMicroYuan, 9_999_999L));
        var result = await before.QueryAsync(other.Id, ComplexQuestion, TZ_CN, default);
        Assert.Equal(GenieIntent.NextClass, result.Intent);
        Assert.Equal(1, mock.Calls);
        Assert.Equal(0, (await db.Users.AsNoTracking().SingleAsync(u => u.Id == other.Id)).AiDailyQuotaUsed);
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
        Assert.Contains("校园论坛", log.References);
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
