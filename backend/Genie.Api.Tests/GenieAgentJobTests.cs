using System.Security.Claims;
using Genie.Api.Controllers;
using Genie.Api.Data;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Genie;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Genie.Api.Tests;

public class GenieAgentJobTests
{
    private const string Topic = "依赖倒置原则";
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublicQa_AnswersWithPublicEvidenceAcrossTags(bool tagged)
    {
        await using var db = TestDb.Create();
        var member = await TestDb.CreateUserAsync(db, "member@test.com");
        var author = await TestDb.CreateUserAsync(db, "visitor@test.com");
        var boards = new BoardService(db);
        var ids = new List<Guid>();
        foreach (var name in new[] { "软件工程", "系统设计" })
        {
            var course = await TestDb.CreateCourseAsync(db, member.Id, name);
            ids.Add(course.Id);
            await boards.PublishAsync(member.Id, new CreatePostRequest
                { Title = Topic, Content = Topic + "讨论", CourseIds = [course.Id] }, Ct);
        }
        var question = await boards.PublishAsync(author.Id, new CreatePostRequest
            { Title = Topic, Content = "怎么理解", CourseIds = tagged ? ids.ToArray() : [] }, Ct);
        var generator = new RecordingGenerator();
        await CreateAgent(db, generator, confidence: 1).RunAsync(question.Id, Ct);
        Assert.Equal(1, generator.Calls);
        var answer = Assert.Single((await boards.GetPostAsync(author.Id, question.Id, Ct))!.Comments);
        Assert.True(answer.IsAIAnswer);
        Assert.Equal(2, answer.AISources!.Count);
    }

    [Fact]
    public async Task Trigger_OnlyAuthorCanEnqueue_AndReturnsBeforeProcessing()
    {
        var (db, author, post) = await CreateThreadAsync();
        await using var database = db;
        var anotherUser = await TestDb.CreateUserAsync(db, "member@test.com");
        db.Enrollments.Add(new Enrollment
        {
            UserId = anotherUser.Id,
            CourseOfferingId = post.Board!.CourseOfferingId,
            Status = EnrollmentStatus.Active
        });
        await db.SaveChangesAsync();

        var jobs = new RecordingJobClient();
        var agent = CreateAgent(db, new RecordingGenerator());
        var denied = await Controller(anotherUser.Id).Trigger(post.Id, agent, jobs, Ct);
        Assert.IsType<NotFoundResult>(denied);
        Assert.Null(jobs.Job);

        var accepted = await Controller(author.Id).Trigger(post.Id, agent, jobs, Ct);
        Assert.IsType<AcceptedAtActionResult>(accepted);
        Assert.Equal(typeof(GenieAgentJob), jobs.Job!.Type);
        Assert.Equal(nameof(GenieAgentJob.RunAsync), jobs.Job.Method.Name);
        Assert.Equal(post.Id, Assert.IsType<Guid>(jobs.Job.Args[0]));
        Assert.Empty(await db.Comments.ToListAsync(Ct));
    }

    [Fact]
    public async Task Run_WithEvidence_WritesOneAnswerAndTraceableCitationsAcrossRetries()
    {
        var (db, author, post) = await CreateThreadAsync(evidenceCount: 3);
        await using var database = db;
        var generator = new RecordingGenerator();
        var agent = CreateAgent(db, generator);

        await agent.RunAsync(post.Id, Ct);
        await agent.RunAsync(post.Id, Ct);

        var detail = await new BoardService(db).GetPostAsync(author.Id, post.Id, Ct);
        var answer = Assert.Single(detail!.Comments);
        Assert.True(answer.IsAIAnswer);
        Assert.False(answer.IsGenieGuidance);
        Assert.True(answer.Confidence >= 0.7);
        Assert.Equal(3, answer.AISources!.Count);
        Assert.All(answer.AISources, source =>
        {
            Assert.NotEqual(post.Id, source.PostId);
            Assert.Equal($"/api/posts/{source.PostId}", source.SourceUrl);
        });
        Assert.Equal(AILevel.L2_Model, (await db.Comments.SingleAsync(Ct)).AILevel);
        Assert.Equal(1, detail.Post.ReplyCount);
        Assert.Equal(1, generator.Calls);
        var runs = await db.GenieAgentRuns.AsNoTracking().ToListAsync(Ct);
        var answered = Assert.Single(runs, run => run.Outcome == GenieAgentOutcome.Answered);
        Assert.Equal(3, answered.EvidenceCount);
        Assert.True(answered.ModelAttempted);
        Assert.Single(runs, run => run.Outcome == GenieAgentOutcome.Superseded);
        Assert.Equal(GenieTriggerState.Ineligible, await agent.GetTriggerStateAsync(post.Id, author.Id, Ct));
    }

    [Fact]
    public async Task Run_WithOnlyOneOtherPost_WritesGuidanceWithoutCallingGenerator()
    {
        var (db, author, post) = await CreateThreadAsync(evidenceCount: 1);
        await using var database = db;
        var generator = new RecordingGenerator();
        var agent = CreateAgent(db, generator, confidence: 1);

        await agent.RunAsync(post.Id, Ct);

        var detail = await new BoardService(db).GetPostAsync(author.Id, post.Id, Ct);
        var guidance = Assert.Single(detail!.Comments);
        Assert.True(guidance.IsGenieGuidance);
        Assert.False(guidance.IsAIAnswer);
        Assert.Null(guidance.AISources);
        Assert.Equal(0, generator.Calls);
        Assert.False(await db.Posts.Where(item => item.Id == post.Id).Select(item => item.HasHumanReply).SingleAsync(Ct));
    }

    [Fact]
    public async Task Run_BelowConfidenceThreshold_SkipsGenerator()
    {
        var (db, _, post) = await CreateThreadAsync(evidenceCount: 3);
        await using var database = db;
        var generator = new RecordingGenerator();

        await CreateAgent(db, generator, confidence: 0.69).RunAsync(post.Id, Ct);

        Assert.True((await db.Comments.SingleAsync(Ct)).IsGenieGuidance);
        Assert.Equal(0, generator.Calls);
    }

    [Fact]
    public async Task Run_UnrelatedEnglishPosts_DoNotCountAsEvidence()
    {
        var (db, _, post) = await CreateThreadAsync(evidenceCount: 3);
        await using var database = db;
        post.Title = "Quantum chromodynamics";
        post.Content = "Explain quark color charge";
        foreach (var other in await db.Posts.Where(item => item.Id != post.Id).ToListAsync(Ct))
        {
            other.Title = "Dependency inversion principle";
            other.Content = "Please explain how high-level and low-level modules depend on abstractions.";
        }
        await db.SaveChangesAsync(Ct);
        var generator = new RecordingGenerator();

        await CreateAgent(db, generator).RunAsync(post.Id, Ct);

        Assert.True((await db.Comments.SingleAsync(Ct)).IsGenieGuidance);
        Assert.Equal(0, generator.Calls);
    }

    [Fact]
    public async Task Migration_EnforcesOneAnswerAndOneGuidancePerPost()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(Ct);
        await using var db = new GenieDbContext(new DbContextOptionsBuilder<GenieDbContext>()
            .UseSqlite(connection).Options);
        await db.Database.MigrateAsync(Ct);
        var author = await TestDb.CreateUserAsync(db, "migration@test.com");
        var course = await TestDb.CreateCourseAsync(db, author.Id, "软件工程");
        var post = new Post { BoardId = course.CourseBoard!.Id, AuthorId = author.Id, Title = Topic };
        db.Posts.Add(post);
        await db.SaveChangesAsync(Ct);

        db.Comments.Add(new Comment { PostId = post.Id, Content = "引导", IsGenieGuidance = true });
        await db.SaveChangesAsync(Ct);
        db.Comments.Add(new Comment { PostId = post.Id, Content = "保留的回答", IsAIAnswer = true });
        await db.SaveChangesAsync(Ct);
        db.Comments.Add(new Comment { PostId = post.Id, Content = "重复回答", IsAIAnswer = true });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Run_WhenGeneratorTimesOut_WritesGuidance()
    {
        var (db, _, post) = await CreateThreadAsync(evidenceCount: 3);
        await using var database = db;
        var generator = new RecordingGenerator(_ => new TaskCompletionSource<GeneratedAnswer>().Task,
            usesExternalModel: true);

        await CreateAgent(db, generator, timeoutMs: 20).RunAsync(post.Id, Ct).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.True((await db.Comments.SingleAsync(Ct)).IsGenieGuidance);
        Assert.Equal(1, generator.Calls);
        var run = await db.GenieAgentRuns.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(GenieAgentOutcome.GenerationTimedOut, run.Outcome);
        Assert.True(run.ModelAttempted);
        Assert.NotNull(run.GenerationTimeMs);
    }

    [Fact]
    public async Task Run_UnexpectedGenerationError_RecordsFailureAndLetsHangfireRetry()
    {
        var (db, _, post) = await CreateThreadAsync(evidenceCount: 3);
        await using var database = db;
        var generator = new RecordingGenerator(_ => throw new InvalidOperationException("generator failed"),
            usesExternalModel: true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateAgent(db, generator).RunAsync(post.Id, Ct));

        var run = await db.GenieAgentRuns.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(GenieAgentOutcome.Failed, run.Outcome);
        Assert.Equal(3, run.EvidenceCount);
        Assert.True(run.ModelAttempted);
        Assert.Empty(await db.Comments.ToListAsync(Ct));
    }

    [Fact]
    public async Task Run_WhenHumanReplyArrivesDuringGeneration_DoesNotWriteAnAgentComment()
    {
        var (db, author, post) = await CreateThreadAsync(evidenceCount: 3);
        await using var database = db;
        var boards = new BoardService(db);
        var generator = new RecordingGenerator(async ct =>
        {
            await boards.CreateCommentAsync(author.Id, post.Id, new CreateCommentRequest { Content = "人工解答" }, ct);
            return new GeneratedAnswer("模型回答", true);
        });

        await CreateAgent(db, generator).RunAsync(post.Id, Ct);

        var comment = await db.Comments.SingleAsync(Ct);
        Assert.Equal(author.Id, comment.AuthorId);
        Assert.False(comment.IsAIAnswer);
        Assert.Equal(1, (await boards.GetPostAsync(author.Id, post.Id, Ct))!.Post.ReplyCount);
    }

    [Theory]
    [InlineData(PostZone.Casual, false)]
    [InlineData(PostZone.QnA, true)]
    public async Task Run_RespectsBoardZoneAndAiOptOut(PostZone zone, bool aiDisabled)
    {
        var (db, author, post) = await CreateThreadAsync();
        await using var database = db;
        post.Zone = zone;
        author.AIDisabled = aiDisabled;
        await db.SaveChangesAsync(Ct);
        var generator = new RecordingGenerator();
        var agent = CreateAgent(db, generator);

        Assert.Equal(GenieTriggerState.Ineligible, await agent.GetTriggerStateAsync(post.Id, author.Id, Ct));
        await agent.RunAsync(post.Id, Ct);

        Assert.Empty(await db.Comments.ToListAsync(Ct));
        Assert.Equal(0, generator.Calls);
    }

    private static async Task<(GenieDbContext Db, User Author, Post Post)> CreateThreadAsync(int evidenceCount = 0)
    {
        var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, "author@test.com");
        var course = await TestDb.CreateCourseAsync(db, author.Id, "软件工程");
        var board = course.CourseBoard!;
        var post = new Post { BoardId = board.Id, AuthorId = author.Id, Title = Topic, Content = "这个原则怎么理解？" };
        db.Posts.Add(post);
        for (var i = 1; i <= evidenceCount; i++)
        {
            db.Posts.Add(new Post
            {
                BoardId = board.Id,
                AuthorId = author.Id,
                Title = $"{Topic}讨论 {i}",
                Content = $"{Topic}要求高层和低层都依赖抽象，可以结合接口设计理解。"
            });
        }
        await db.SaveChangesAsync(Ct);
        return (db, author, post);
    }

    private static GenieAgentJob CreateAgent(GenieDbContext db, RecordingGenerator generator,
        double? confidence = null, int timeoutMs = 8000)
    {
        var config = GenieTestFactory.Configuration(new() { ["Genie:AgentGenerationTimeoutMs"] = timeoutMs.ToString() });
        IConfidenceCalculator calculator = confidence is double value
            ? new FixedConfidence(value)
            : new WeightedConfidenceCalculator(config);
        return new GenieAgentJob(db, new KeywordConceptRetriever(db), calculator, generator, config,
            NullLogger<GenieAgentJob>.Instance);
    }

    private static GenieController Controller(Guid userId) => new(null!)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", userId.ToString())], "test"))
            }
        }
    };

    private sealed class RecordingJobClient : IBackgroundJobClient
    {
        public Job? Job { get; private set; }

        public string Create(Job job, IState state)
        {
            Job = job;
            return "test-job";
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
    }

    private sealed class FixedConfidence(double score) : IConfidenceCalculator
    {
        public ConfidenceBreakdown Calculate(string question, IReadOnlyList<RetrievedPost> posts, bool courseMatched)
            => new(0, 0, 0, 0, 0, score);
    }

    private sealed class RecordingGenerator(Func<CancellationToken, Task<GeneratedAnswer>>? run = null,
        bool usesExternalModel = false) : IAnswerGenerator
    {
        public int Calls { get; private set; }
        public bool UsesExternalModel => usesExternalModel;

        public Task<GeneratedAnswer> GenerateAsync(string question, IReadOnlyList<RetrievedPost> context,
            CancellationToken cancellationToken)
        {
            Calls++;
            return run?.Invoke(cancellationToken) ?? Task.FromResult(new GeneratedAnswer("模型回答", true));
        }
    }
}
