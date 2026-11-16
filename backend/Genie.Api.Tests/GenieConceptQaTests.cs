using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Genie;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 方案第七步「概念问答（RAG + 置信度）」验收测试：
/// 检索板块 QnA 内容 → 加权置信度（权重来自配置）→ 达阈值带引用回答，不足拒答并推荐提问对象。
/// 当前回答生成为 L1 抽取式（不调用大模型）。
/// </summary>
public class GenieConceptQaTests
{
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
        Assert.Contains("课程板块", log.References);
    }

    // 2) 无相关内容 → 拒答并推荐提问对象，记录低置信度
    [Fact]
    public async Task NoRelevantContent_RefusesWithSuggestion()
    {
        var (db, genie, user, _) = await CreateUserWithBoardAndPostsAsync("软件工程", 0);

        var response = await genie.QueryAsync(user.Id, QuestionWithCourse, TZ_CN, CancellationToken.None);

        Assert.Equal(GenieAnswerType.Concept, response.AnswerType);
        Assert.Contains("还没有找到足够的课程资料", response.Answer);
        Assert.Contains("《软件工程》板块", response.Answer); // 推荐提问对象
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
