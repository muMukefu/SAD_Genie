using Genie.Api.Services.Genie;
using Genie.Api.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using System.Text.Json;
using Genie.Api.Controllers;
using Genie.Api.DTOs.Boards;
using Genie.Api.DTOs.Community;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Search;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

[Collection("PostgreSQL")]
public partial class CommunitySearchTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    private readonly MemoryCache memory = new(new MemoryCacheOptions());
    public void Dispose() => memory.Dispose();

    private sealed class Stub(string reply) : IGenieChatCompletion, IHttpClientFactory
    {
        public TaskCompletionSource<string>? Pending { get; init; }
        public List<string> Inputs { get; } = [];
        public HttpClient CreateClient(string name) => throw new NotSupportedException();
        public Task<string> ChatAsync(string instructions, string input, CancellationToken cancellationToken)
        {
            Inputs.Add(input);
            if (Pending != null) return Pending.Task;
            return reply switch
            {
                "timeout" => throw new OperationCanceledException(),
                "error" => throw new HttpRequestException(),
                _ => Task.FromResult(reply)
            };
        }
    }

    private CommunitySearchService Build(GenieDbContext db, Stub? school = null, SearchSummaryCache? cache = null,
        string deployment = "school")
    {
        var config = GenieTestFactory.Configuration(new()
        {
            ["Genie:Model:EnableChat"] = (school != null).ToString(),
            ["Genie:Model:ChatDeployment"] = deployment
        });
        var custom = new CustomAiClient(school ?? new Stub(""));
        var credentials = new AiCredentials(db, new EphemeralDataProtectionProvider(), custom);
        return new(db, new GenieChatModelClient(db, credentials, custom, config, TimeProvider.System,
            NullLogger<GenieChatModelClient>.Instance, school), cache ?? new SearchSummaryCache(memory));
    }

    [Fact]
    public async Task ModelPreferenceChangesDoNotPublishCommentsOrResetUsage()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "settings@example.invalid");
        var clock = TimeProvider.System;
        user.AiDailyQuotaDate = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        user.AiDailyQuotaUsed = 4;
        await db.SaveChangesAsync();
        var boards = new BoardService(db);
        var post = await boards.PublishAsync(user.Id, new()
            { Title = "讨论", Content = "问题", Zone = PostZone.QnA }, default);
        var credentials = new AiCredentials(db, new EphemeralDataProtectionProvider(), new CustomAiClient(new Stub("")));
        var controller = new AiPreferencesController(db, credentials, clock)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", user.Id.ToString())]))
                }
            }
        };
        Assert.IsType<NoContentResult>(await controller.Put(new() { AiProvider = AiProvider.Custom }, default));
        var result = Assert.IsType<OkObjectResult>(await controller.Get(default));
        var settings = Assert.IsType<AiPreferenceResponse>(result.Value);
        Assert.Equal(AiProvider.Custom, settings.AiProvider);
        Assert.Equal(4, settings.DailyQuota.Used);
        Assert.Equal(50, settings.DailyQuota.Limit);
        Assert.Empty((await boards.GetPostAsync(user.Id, post.Id, default))!.Comments);
    }

    private static async Task<Guid> SeedAsync(GenieDbContext db)
    {
        var user = await TestDb.CreateUserAsync(db, "author@example.org");
        for (int i = 0; i < 6; i++)
            db.Posts.Add(new() { AuthorId = user.Id, Title = $"DDL 课程{i}", Content = "讨论",
                CreatedAt = new DateTime(2026, 1, 1).AddDays(i) });
        await db.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task ModelChangeAndAbsoluteExpirationRegenerateSummary()
    {
        await using var db = TestDb.Create();
        var id = await SeedAsync(db);
        var clock = new CacheClock();
        using var store = new MemoryCache(new MemoryCacheOptions { Clock = clock });
        var cache = new SearchSummaryCache(store);
        var stub = new Stub("""{"summary":"摘要"}""");
        var search = Build(db, stub, cache);
        await search.SearchAsync(id, "ddl", null, null, 6, default);
        clock.UtcNow = clock.UtcNow.AddMinutes(9);
        await search.SearchAsync(id, "ddl", null, null, 6, default);
        Assert.Single(stub.Inputs);
        await Build(db, stub, cache, "other").SearchAsync(id, "ddl", null, null, 6, default);
        Assert.Equal(2, stub.Inputs.Count);
        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        await search.SearchAsync(id, "ddl", null, null, 6, default);
        Assert.Equal(3, stub.Inputs.Count);
    }

    private sealed class CacheClock : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    [Fact]
    public async Task CacheUsesNormalizedQueryUserAllIdsAndSourceText()
    {
        await using var db = TestDb.Create();
        var id = await SeedAsync(db);
        var other = await TestDb.CreateUserAsync(db, "other@example.org");
        var stub = new Stub("""{"summary":"课程讨论"}""");
        var cache = new SearchSummaryCache(memory);
        var service = Build(db, stub, cache);
        await service.SearchAsync(id, "DDL", null, null, 6, default);
        var hit = await Build(db, stub, cache).SearchAsync(id, "ＤｄＬ", null, null, 6, default);
        Assert.Equal("课程讨论", hit.Summary);
        Assert.Equal(5, hit.SummaryPostCount);
        Assert.Single(stub.Inputs);
        Assert.Null((await Build(db, null, cache).SearchAsync(id, "ddl", null, null, 6, default)).Summary);
        await service.SearchAsync(other.Id, "ddl", null, null, 6, default);
        await service.SearchAsync(id, "课程", null, null, 6, default);
        await service.SearchAsync(id, "ddl", null, null, 5, default);
        Assert.Equal(4, stub.Inputs.Count);
        await db.Posts.Where(p => p.Title == "DDL 课程5").ExecuteUpdateAsync(s => s.SetProperty(p => p.Content, "更新"));
        await service.SearchAsync(id, "ddl", null, null, 5, default);
        Assert.Equal(5, stub.Inputs.Count);
        Assert.Equal(4, await db.Users.Where(u => u.Id == id).Select(u => u.AiDailyQuotaUsed).SingleAsync());
    }

    [Fact]
    public async Task ConcurrentRequestsShareLastQuotaAndCancelledWaiterDoesNotCancelGeneration()
    {
        await using var db = TestDb.Create();
        var id = await SeedAsync(db);
        var today = DateOnly.FromDateTime(DateTime.Now);
        await db.Users.ExecuteUpdateAsync(s => s.SetProperty(u => u.AiDailyQuotaDate, today)
            .SetProperty(u => u.AiDailyQuotaUsed, 49));
        await using var second = new GenieDbContext(new DbContextOptionsBuilder<GenieDbContext>()
            .UseSqlite(db.Database.GetDbConnection()).Options);
        var cache = new SearchSummaryCache(memory);
        var stub = new Stub("") { Pending = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var first = Build(db, stub, cache).SearchAsync(id, "ddl", null, null, 6, default);
        Assert.Single(stub.Inputs);
        var follower = Build(second, stub, cache);
        using var cancel = new CancellationTokenSource();
        var abandoned = follower.SearchAsync(id, "ddl", null, null, 6, cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        var next = follower.SearchAsync(id, "DDL", null, null, 6, default);
        Assert.False(next.IsCompleted);
        stub.Pending.SetResult("""{"summary":"最后一次"}""");
        Assert.Equal("最后一次", (await first).Summary);
        Assert.Equal("最后一次", (await next).Summary);
        Assert.Equal("最后一次", (await follower.SearchAsync(id, "ddl", null, null, 6, default)).Summary);
        var exhausted = await follower.SearchAsync(id, "课程", null, null, 6, default);
        Assert.Null(exhausted.Summary);
        Assert.Equal(6, exhausted.Items.Count);
        Assert.Single(stub.Inputs);
        Assert.Equal(50, await db.Users.Select(u => u.AiDailyQuotaUsed).SingleAsync());
    }

    [Fact]
    public void PostgresTranslatesCandidateFilterWithoutAConnection()
    {
        using var db = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql("Host=localhost;Database=translation_only").Options);
        var sql = Build(db).Candidates(new SearchMatcher("ddl"), null, null).ToQueryString();
        Assert.Contains(" ~ ", sql);
        Assert.Contains("EXISTS", sql);
        Assert.Contains("ORDER BY", sql);
        // 拆不出字母、数字或汉字的查询也必须能翻译：按字面量转义后仍走正则初筛。
        var symbol = Build(db).Candidates(new SearchMatcher("📚  📚"), null, null).ToQueryString();
        Assert.Contains(" ~ ", symbol);
        // 初筛条件本身（不受参数化影响）由 CandidatePatternKeepsSymbolQueriesReachable 覆盖。
    }

    [Fact]
    public async Task SortsBothGroupsBeforeLimitAndSummarizesOnlyFirstFive()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        var titles = new[] { "DDL旧", "ＤＤＬ新", "提交期限", "作业", "截止", "作业讨论", "问答", "无关" };
        for (int i = 0; i < titles.Length; i++)
            db.Posts.Add(new() { Title = titles[i], AuthorId = user.Id, Content = i == 6 ? "作业" : "正文",
                CreatedAt = new DateTime(2026, 1, 1).AddMinutes(i) });
        await db.SaveChangesAsync();
        var stub = new Stub("""{"summary":"讨论作业截止时间。"}""");
        var service = Build(db, stub);
        Assert.Equal(7, await service.Candidates(new SearchMatcher("ddl"), null, null).CountAsync());
        var one = await service.SearchAsync(user.Id, "ddl", null, null, 1, default);
        Assert.Null(one.Summary);
        Assert.Empty(stub.Inputs);
        var result = await service.SearchAsync(user.Id, "ddl", null, null, 6, default);
        Assert.Equal(new[] { 1, 0, 6, 5, 4, 3 }.Select(i => titles[i]), result.Items.Select(p => p.Title));
        Assert.Equal("讨论作业截止时间。", result.Summary);
        Assert.Equal(5, result.SummaryPostCount);
        using var doc = JsonDocument.Parse(Assert.Single(stub.Inputs));
        var inputs = doc.RootElement.EnumerateArray().ToArray();
        Assert.Equal(result.Items.Take(5).Select(i => i.Title), inputs.Select(i => i.GetProperty("title").GetString()));
        Assert.All(inputs, i => Assert.Equal(new[] { "title", "excerpt" }, i.EnumerateObject().Select(p => p.Name)));
        Assert.Equal(1, await db.Users.Select(u => u.AiDailyQuotaUsed).SingleAsync());
    }

    [Theory]
    [InlineData("timeout")]
    [InlineData("error")]
    [InlineData("bad json")]
    [InlineData("too long")]
    public async Task ModelFailureKeepsSearchResults(string reply)
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        foreach (var title in new[] { "作业截止日期", "作业截止时间" })
            db.Posts.Add(new() { Title = title, AuthorId = user.Id, Content = "正文" });
        await db.SaveChangesAsync();
        var stub = new Stub(reply == "too long" ? JsonSerializer.Serialize(new { summary = new string('字', 121) }) : reply);
        var result = await Build(db, stub).SearchAsync(user.Id, "作业截止时间", null, null, 10, default);
        Assert.Single(stub.Inputs);
        Assert.Equal(2, result.Items.Count);
        Assert.Null(result.Summary);
        Assert.Equal(0, result.SummaryPostCount);
        var retry = new Stub("""{"summary":"重试成功"}""");
        var recovered = await Build(db, retry).SearchAsync(user.Id, "作业截止时间", null, null, 10, default);
        Assert.Equal("重试成功", recovered.Summary);
        Assert.Single(retry.Inputs);
    }

    [Theory]
    [InlineData("ＤＤＬ", "作业截止")]
    [InlineData("考试", "测验")]
    [InlineData("高数", "高等数学")]
    [InlineData("线代", "线性代数")]
    [InlineData("大物", "大学物理")]
    [InlineData("SAD", "系统分析与设计")]
    [InlineData("db", "数据库原理")]
    [InlineData("计网", "计算机网络")]
    [InlineData("操系", "操作系统")]
    [InlineData("PPT", "课件")]
    [InlineData("高数考试", "高等数学考试")]
    [InlineData("作业截止时间", "作业截止日期")]
    public void SimilarMatchesFavorTitle(string query, string text)
    {
        var matcher = new SearchMatcher(query);
        var title = matcher.Match(text, "", []);
        var body = matcher.Match("", text, []);
        Assert.Equal(SearchMatchType.Similar, title?.Type);
        Assert.Equal(SearchMatchType.Similar, body?.Type);
        Assert.True(title?.Similarity > body?.Similarity);
        Assert.InRange(title!.Value.Similarity!.Value, 0, 1);
    }

    [Fact]
    public void NormalizesWidthWhitespaceAndCaseAndChecksWordBoundaries()
    {
        var match = new SearchMatcher("  ＤＤＬ   today ").Match("ddl today", "", []);
        Assert.Equal(SearchMatchType.Exact, match?.Type);
        Assert.Null(match?.Similarity);
        Assert.Null(new SearchMatcher("DB").Match("MongoDB", "", []));
        Assert.Null(new SearchMatcher("DDL").Match("篮球赛", "报名", []));
    }

    [Fact]
    public async Task ValidateInputsBeforeQuerying()
    {
        await using var db = TestDb.Create();
        var api = new CommunityController(db) { ControllerContext = new ControllerContext {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())])) }
        }};
        var search = Build(db);
        foreach (var q in new[] { null, "  ", new string('字', 51) })
            Assert.IsType<BadRequestObjectResult>((await api.Search(search, default, q)).Result);
        foreach (var limit in new[] { 0, 31 })
            Assert.IsType<BadRequestObjectResult>((await api.Search(search, default, "课", limit: limit)).Result);
        Assert.IsType<BadRequestObjectResult>((await api.Search(search, default, "课", zone: "1")).Result);
        Assert.IsType<BadRequestObjectResult>((await api.Search(search, default, "课",
            courseTag: new string('课', 101))).Result);
        var result = await api.Search(search, default, "  " + new string('课', 50) + " ", limit: 30);
        var response = Assert.IsType<CommunitySearchResponse>(Assert.IsType<OkObjectResult>(result.Result).Value);
        Assert.Equal(50, response.Query.Length);
        Assert.Empty(response.Items);
    }

    [Fact]
    public async Task PublicSearchFiltersBeforeLimitAndNeverReturnsBoardPosts()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "author@example.org");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "高等数学");
        var boards = new BoardService(db);
        var direct = await boards.PublishAsync(user.Id, new CreatePostRequest
            { Title = "DDL", Content = "作业", Zone = PostZone.QnA, CourseIds = [course.Id] }, default);
        var related = await boards.PublishAsync(user.Id, new CreatePostRequest
            { Title = "作业截止", Content = "讨论", Zone = PostZone.Casual }, default);
        await boards.CreatePostAsync(user.Id, (await db.CourseBoards.SingleAsync()).Id,
            new CreatePostRequest { Title = "DDL", Content = "仅板块" }, default);
        await db.Posts.Where(p => p.Id == direct.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, DateTime.Now.AddDays(-1)));

        var search = Build(db);
        var result = await search.SearchAsync(user.Id, "ddl", null, null, 20, default);
        Assert.Equal(new[] { direct.Id, related.Id }, result.Items.Select(i => i.PostId));
        Assert.Null(result.Summary);
        Assert.Equal(0, result.SummaryPostCount);
        Assert.Equal(direct.Id, Assert.Single((await search.SearchAsync(user.Id, "ddl", null, null, 1, default)).Items).PostId);
        Assert.Equal(related.Id, Assert.Single((await search.SearchAsync(user.Id, "ddl", null, PostZone.Casual, 20, default)).Items).PostId);
        var tagged = Assert.Single((await search.SearchAsync(user.Id, "高数", course.Code, null, 20, default)).Items);
        Assert.Equal(SearchMatchType.Similar, tagged.MatchType);
        Assert.Equal($"/posts/{direct.Id}", tagged.Url);
        Assert.Empty((await search.SearchAsync(user.Id, "ddl", "高等数学", PostZone.Casual, 20, default)).Items);
    }

    [Fact]
    public async Task PunctuationOnlyQueryReturnsNoResultsAndSkipsModel()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        // 即使帖子里真的出现这些标点，纯标点查询按接口约定也不返回结果。
        db.Posts.Add(new() { AuthorId = user.Id, Title = "？？？", Content = "？？" });
        await db.SaveChangesAsync();
        var stub = new Stub("""{"summary":"不应生成"}""");
        var service = Build(db, stub);
        foreach (var query in new[] { "？？？", "???", "...", "！！！" })
        {
            var result = await service.SearchAsync(user.Id, query, null, null, 20, default);
            Assert.Empty(result.Items);
            Assert.Null(result.Summary);
            Assert.Equal(0, result.SummaryPostCount);
        }
        Assert.Empty(stub.Inputs);
    }

    [Fact]
    public async Task SymbolOnlyQueryStillMatchesLiterally()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        db.Posts.Add(new() { AuthorId = user.Id, Title = "📚 期末复习资料", Content = "正文" });
        db.Posts.Add(new() { AuthorId = user.Id, Title = "校园活动", Content = "正文" });
        await db.SaveChangesAsync();
        var item = Assert.Single((await Build(db).SearchAsync(user.Id, "📚", null, null, 20, default)).Items);
        Assert.Equal("📚 期末复习资料", item.Title);
        Assert.Equal(SearchMatchType.Exact, item.MatchType);
    }

    [Fact]
    public async Task FindsExactMatchesBehindManySimilarCandidates()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        var start = new DateTime(2026, 1, 1);
        // 600 条同义词候选排在前面，完全匹配的帖子在最后，防止将来用候选上限把 Exact 截掉。
        for (var i = 0; i < 600; i++)
            db.Posts.Add(new() { AuthorId = user.Id, Title = $"作业提醒{i}", Content = "正文",
                CreatedAt = start.AddMinutes(i) });
        for (var i = 0; i < 3; i++)
            db.Posts.Add(new() { AuthorId = user.Id, Title = $"DDL 通知{i}", Content = "正文",
                CreatedAt = start.AddMinutes(-1 - i) });
        await db.SaveChangesAsync();
        var result = await Build(db).SearchAsync(user.Id, "ddl", null, null, 5, default);
        Assert.Equal(new[] { "DDL 通知0", "DDL 通知1", "DDL 通知2", "作业提醒599", "作业提醒598" },
            result.Items.Select(i => i.Title));
        Assert.Equal(new[] { SearchMatchType.Exact, SearchMatchType.Exact, SearchMatchType.Exact,
            SearchMatchType.Similar, SearchMatchType.Similar }, result.Items.Select(i => i.MatchType));
    }

    [Fact]
    public async Task SynonymQueriesRecallSimilarPostsForEveryGroup()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        // Issue #48 验收要求十组同义查询至少八组召回相似结果，这里逐组验证。
        var groups = new (string Query, string Title)[]
        {
            ("ddl", "作业提交说明"), ("考试", "测验安排"), ("高数", "高等数学复习"),
            ("线代", "线性代数习题"), ("大物", "大学物理实验"), ("sad", "系统分析与设计答辩"),
            ("db", "数据库原理作业"), ("计网", "计算机网络实验"), ("操系", "操作系统课程设计"),
            ("ppt", "课件下载")
        };
        var createdAt = new DateTime(2026, 1, 1);
        foreach (var (_, title) in groups)
            db.Posts.Add(new() { AuthorId = user.Id, Title = title, Content = "正文",
                CreatedAt = createdAt = createdAt.AddMinutes(1) });
        await db.SaveChangesAsync();
        var service = Build(db);
        foreach (var (query, title) in groups)
        {
            var items = (await service.SearchAsync(user.Id, query, null, null, 20, default)).Items;
            var hit = items.Single(item => item.Title == title);
            Assert.Equal(SearchMatchType.Similar, hit.MatchType);
        }
    }

    [Fact]
    public async Task CourseTagHitIsExactAndHasNoSimilarity()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "author@example.org");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库原理");
        // 标题和正文都没有课程名，只有课程标签命中：按设计判为完全匹配。
        db.Posts.Add(new()
        {
            AuthorId = user.Id, Title = "期末考试重点有哪些", Content = "老师最后一节课划重点了吗",
            Tags = [new PostCourseTag { CourseOfferingId = course.Id }]
        });
        await db.SaveChangesAsync();
        var item = Assert.Single((await Build(db).SearchAsync(user.Id, "数据库原理", null, null, 20, default)).Items);
        Assert.Equal(SearchMatchType.Exact, item.MatchType);
        Assert.Null(item.Similarity);
        Assert.Equal(new[] { "数据库原理" }, item.CourseTags);
        Assert.Equal("数据库原理", item.BoardName);
    }

    [Fact]
    public void CandidatePatternKeepsSymbolQueriesReachable()
    {
        // 全角符号经 FormKC 变成 ASCII 标点，SQL 初筛要同时覆盖全角与半角写法。
        var plus = new SearchMatcher("＋＋").CandidatePattern();
        Assert.Contains(@"\+\+", plus);
        Assert.Contains("^ -~", plus);
        // 连续空格在标准化后被折叠，SQL 初筛按空白拆开，各种空格写法都能召回。
        var books = new SearchMatcher("📚  📚").CandidatePattern();
        Assert.Contains("📚", books);
        Assert.DoesNotContain("📚 📚", books);
        // 重音字母在 SQLite 的 lower() 下不会折叠，靠兜底分支保证不被排除。
        var accented = new SearchMatcher("É").CandidatePattern();
        Assert.Contains("é", accented);
        Assert.Contains("^ -~", accented);
        Assert.Contains("ddl", new SearchMatcher("DDL").CandidatePattern());
    }

    [Fact]
    public async Task SqlPrefilterNeverDropsWhatTheMatcherAccepts()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        // 三种曾被 SQL 初筛排除、但匹配器判为完全匹配的输入。
        var values = new[] { "＋＋", "📚  📚", "É" };
        foreach (var value in values)
            db.Posts.Add(new() { AuthorId = user.Id, Title = value, Content = "正文" });
        await db.SaveChangesAsync();
        var service = Build(db);
        foreach (var value in values)
        {
            var matcher = new SearchMatcher(value);
            Assert.NotNull(matcher.Match(value, "正文", []));
            Assert.NotEmpty(await service.Candidates(matcher, null, null).Select(p => p.Id).ToListAsync());
            var item = Assert.Single((await service.SearchAsync(user.Id, value, null, null, 20, default)).Items);
            Assert.Equal(value, item.Title);
            Assert.Equal(SearchMatchType.Exact, item.MatchType);
        }
    }

    [Fact]
    public async Task ExcerptKeepsWholeCodePointsAtTheBoundary()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        var limit = string.Concat(Enumerable.Repeat("📚", 120));
        db.Posts.Add(new() { AuthorId = user.Id, Title = "DDL 边界一", Content = limit,
            CreatedAt = new DateTime(2026, 1, 2) });
        db.Posts.Add(new() { AuthorId = user.Id, Title = "DDL 边界二", Content = limit + "📚",
            CreatedAt = new DateTime(2026, 1, 1) });
        await db.SaveChangesAsync();
        var items = (await Build(db).SearchAsync(user.Id, "ddl", null, null, 20, default)).Items;
        Assert.Equal(limit, items[0].Excerpt);
        Assert.Equal(limit + "…", items[1].Excerpt);
    }
}
