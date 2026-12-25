using System.Diagnostics;
using Genie.Api.Data;
using Genie.Api.DTOs.Community;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Search;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

public partial class CommunitySearchTests
{
    [PostgresTests.RequiresPostgres]
    public async Task PostgresSearchBaseline()
    {
        await using var db = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("GENIE_TEST_POSTGRES")).Options);
        await db.Database.MigrateAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        Assert.False(await db.Posts.AnyAsync(), "Use a disposable test database with no posts.");
        var author = await TestDb.CreateUserAsync(db, "author@example.invalid");
        var reader = await TestDb.CreateUserAsync(db, "reader@example.invalid");
        var course = await TestDb.CreateCourseAsync(db, author.Id, "高等数学");
        var board = await db.CourseBoards.SingleAsync(b => b.CourseOfferingId == course.Id);
        var start = new DateTime(2026, 1, 1);
        for (var i = 0; i < 5000; i++)
        {
            var post = new Post
            {
                AuthorId = author.Id, CreatedAt = start.AddMinutes(i),
                Title = i switch
                {
                    0 => "ＤＤＬ通知",
                    < 10 => $"DDL 讨论{i}",
                    < 50 => $"作业截止日期{i}",
                    _ => $"校园活动{i}"
                },
                Content = "讨论课程学习与校园生活，欢迎分享经验。",
                Zone = i == 49 ? PostZone.Casual : PostZone.QnA
            };
            if (i % 20 == 0) post.Tags.Add(new PostCourseTag { CourseOfferingId = course.Id });
            db.Posts.Add(post);
        }
        db.Posts.Add(new Post { AuthorId = author.Id, BoardId = board.Id, Title = "DDL 私有", Content = "仅板块" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("ANALYZE \"Posts\"");

        var plain = Build(db);
        var count = await plain.Candidates(new SearchMatcher("ddl"), null, null).CountAsync();
        Assert.Equal(50, count);
        var result = await plain.SearchAsync(reader.Id, "ddl", null, null, 20, default);
        Assert.Equal(20, result.Items.Count);
        Assert.All(result.Items.Take(10), i => Assert.Equal(SearchMatchType.Exact, i.MatchType));
        Assert.All(result.Items.Skip(10), i => Assert.Equal(SearchMatchType.Similar, i.MatchType));
        Assert.Equal(Enumerable.Range(0, 10).Reverse().Concat(Enumerable.Range(40, 10).Reverse())
            .Select(i => start.AddMinutes(i)), result.Items.Select(i => i.CreatedAt));
        Assert.Null(result.Summary);
        var casual = await plain.SearchAsync(reader.Id, "ddl", null, PostZone.Casual, 20, default);
        Assert.Equal("作业截止日期49", Assert.Single(casual.Items).Title);
        var tags = await plain.SearchAsync(reader.Id, "高数", course.Code, null, 20, default);
        Assert.Equal(20, tags.Items.Count);
        Assert.All(tags.Items, i => Assert.Contains("高等数学", i.CourseTags));
        Assert.Empty((await plain.SearchAsync(reader.Id, "无此结果", null, null, 20, default)).Items);

        var stub = new Stub("""{"summary":"课程作业讨论"}""");
        var ai = Build(db, stub);
        async Task Measure(string name, bool enabled, bool clear, string query = "ddl")
        {
            const int runs = 30;
            var samples = new List<double>();
            var calls = stub.Inputs.Count;
            for (int i = -3; i < runs; i++)
            {
                if (clear) memory.Clear();
                var stamp = Stopwatch.GetTimestamp();
                var response = await (enabled ? ai : plain).SearchAsync(reader.Id, query, null, null, 20, default);
                var elapsed = Stopwatch.GetElapsedTime(stamp).TotalMilliseconds;
                if (i >= 0) samples.Add(elapsed);
                Assert.Equal(enabled ? 5 : 0, response.SummaryPostCount);
                Assert.Equal(query == "无此结果" ? 0 : 20, response.Items.Count);
            }
            samples.Sort();
            output.WriteLine($"BASELINE {name} n={runs} p50={samples[14]:F2} p95={samples[28]:F2} max={samples[^1]:F2} ms callsWithWarmup={stub.Inputs.Count - calls}");
        }
        await Measure("empty", false, false, "无此结果");
        await Measure("plain", false, false);
        await Measure("miss", true, true);
        await Measure("hit", true, false);
        await Measure("broad", false, false, "校园");
        Assert.Equal(33, stub.Inputs.Count);
        Assert.Equal(33, await db.Users.Where(u => u.Id == reader.Id).Select(u => u.AiDailyQuotaUsed).SingleAsync());

        // Similar-heavy：追加 3,000 条只命中同义词的候选（比全部完全匹配都新），
        // 测量“结果已满后只补完全匹配”这条路径，并验证排在后段的 Exact 不会被漏掉。
        for (var i = 0; i < 3000; i++)
            db.Posts.Add(new Post
            {
                AuthorId = author.Id, CreatedAt = start.AddDays(10).AddMinutes(i),
                Title = $"作业提交{i}", Content = "讨论课程学习与校园生活，欢迎分享经验。",
                Zone = PostZone.QnA
            });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await db.Database.ExecuteSqlRawAsync("ANALYZE \"Posts\"");
        Assert.Equal(3050, await plain.Candidates(new SearchMatcher("ddl"), null, null).CountAsync());
        var similarHeavy = await plain.SearchAsync(reader.Id, "ddl", null, null, 20, default);
        Assert.Equal(20, similarHeavy.Items.Count);
        Assert.All(similarHeavy.Items.Take(10), item => Assert.Equal(SearchMatchType.Exact, item.MatchType));
        Assert.All(similarHeavy.Items.Skip(10), item => Assert.Equal(SearchMatchType.Similar, item.MatchType));
        await Measure("similar", false, false);

        await tx.RollbackAsync();
        Assert.False(await db.Posts.AnyAsync());
    }

    [PostgresTests.RequiresPostgres]
    public async Task PostgresSearchMatchesSymbolAndUnicodeQueries()
    {
        await using var db = new PostgresContext(new DbContextOptionsBuilder<PostgresContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("GENIE_TEST_POSTGRES")).Options);
        await db.Database.MigrateAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        Assert.False(await db.Posts.AnyAsync(), "Use a disposable test database with no posts.");
        var author = await TestDb.CreateUserAsync(db, "author@example.invalid");
        // 全角符号、连续空格、重音字母：SQL 初筛不能比应用层匹配更严格。
        var values = new[] { "＋＋", "📚  📚", "É" };
        foreach (var value in values)
            db.Posts.Add(new Post { AuthorId = author.Id, Title = value, Content = "正文", Zone = PostZone.QnA });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var service = Build(db);
        foreach (var value in values)
        {
            Assert.NotNull(new SearchMatcher(value).Match(value, "正文", []));
            Assert.NotEmpty(await service.Candidates(new SearchMatcher(value), null, null)
                .Select(p => p.Id).ToListAsync());
            var item = Assert.Single((await service.SearchAsync(author.Id, value, null, null, 20, default)).Items);
            Assert.Equal(value, item.Title);
            Assert.Equal(SearchMatchType.Exact, item.MatchType);
        }
        await tx.RollbackAsync();
    }
}
