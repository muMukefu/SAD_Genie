using System.Security.Claims;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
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
                { Zone = PostZone.QnA, Title = Topic, Content = Topic + "讨论", CourseIds = [course.Id] }, Ct);
        }
        var question = await boards.PublishAsync(author.Id, new CreatePostRequest
            { Zone = PostZone.QnA, Title = Topic, Content = "怎么理解", CourseIds = tagged ? ids.ToArray() : [] }, Ct);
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
        Assert.Equal(1, (await db.Posts.AsNoTracking().SingleAsync(p => p.Id == post.Id, Ct)).ReplyCount);
        Assert.Equal(0, detail.Post.ReplyCount); // 历史 AI 评论不计入交流区回复数
        Assert.Equal(1, generator.Calls);
        var runs = await db.GenieAgentRuns.AsNoTracking().ToListAsync(Ct);
        var answered = Assert.Single(runs, run => run.Outcome == GenieAgentOutcome.Answered);
        Assert.Equal(3, answered.EvidenceCount);
        Assert.True(answered.ModelAttempted);
        Assert.Single(runs, run => run.Outcome == GenieAgentOutcome.Superseded);
        Assert.Equal(GenieTriggerState.Ineligible, await agent.GetTriggerStateAsync(post.Id, author.Id, Ct));
    }

    [Fact]
    public async Task Run_WithOnlyOneOtherPost_StillAnswersWithSingleCitation()
    {
        var (db, author, post) = await CreateThreadAsync(evidenceCount: 1);
        await using var database = db;
        var generator = new RecordingGenerator();
        var agent = CreateAgent(db, generator, confidence: 1);

        await agent.RunAsync(post.Id, Ct);

        var detail = await new BoardService(db).GetPostAsync(author.Id, post.Id, Ct);
        var answer = Assert.Single(detail!.Comments);
        Assert.True(answer.IsAIAnswer);
        Assert.False(answer.IsGenieGuidance);
        Assert.Single(answer.AISources!);
        Assert.Equal(1, generator.Calls);
        Assert.False(await db.Posts.Where(item => item.Id == post.Id).Select(item => item.HasHumanReply).SingleAsync(Ct));
    }

    [Fact]
    public async Task Run_BelowConfidenceThreshold_StillAnswersAndRecordsConfidence()
    {
        var (db, _, post) = await CreateThreadAsync(evidenceCount: 3);
        await using var database = db;
        var generator = new RecordingGenerator();

        await CreateAgent(db, generator, confidence: 0.69).RunAsync(post.Id, Ct);

        var comment = await db.Comments.SingleAsync(Ct);
        Assert.True(comment.IsAIAnswer);
        Assert.Equal(0.69, comment.Confidence);
        Assert.Equal(1, generator.Calls);
    }

    [Fact]
    public async Task Run_UnrelatedEnglishPosts_StillAnswerWithoutCitations()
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

        var detail = await new BoardService(db).GetPostAsync(post.AuthorId, post.Id, Ct);
        var answer = Assert.Single(detail!.Comments);
        Assert.True(answer.IsAIAnswer);
        Assert.Empty(answer.AISources!);
        Assert.True(answer.Confidence < 0.4);
        Assert.Equal(1, generator.Calls);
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
    public async Task Run_WhenGeneratorTimesOut_FallsBackToLocal()
    {
        var (db, _, post) = await CreateThreadAsync(evidenceCount: 3);
        await using var database = db;
        var generator = new RecordingGenerator(_ => new TaskCompletionSource<GeneratedAnswer>().Task,
            usesExternalModel: true);

        await CreateAgent(db, generator, timeoutMs: 20).RunAsync(post.Id, Ct).WaitAsync(TimeSpan.FromSeconds(2));

        Assert.Equal("L1", (await db.Comments.SingleAsync(Ct)).AiModelName);
        Assert.Contains("超时", (await db.Posts.AsNoTracking().SingleAsync(p => p.Id == post.Id)).AiReplySkipReason);
        Assert.Equal(1, generator.Calls);
        var run = await db.GenieAgentRuns.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(GenieAgentOutcome.Answered, run.Outcome);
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

    private const string Secret = "test-only-credential-value";

    private sealed class FakeModel(string mode) : HttpMessageHandler, IHttpClientFactory
    {
        public int Calls { get; private set; }
        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal(Secret, request.Headers.Authorization!.Parameter);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var probe = Calls == 1;
            Assert.Equal(probe ? 4 : 800, body.RootElement.GetProperty("max_tokens").GetInt32());
            if (mode == "reject" || (!probe && mode == "down"))
                throw new HttpRequestException(Secret);
            var content = probe ? "OK" : mode == "invalid" ? """{"answer":"错误","citations":[1,99]}"""
                : """{"answer":"有效回答","citations":[1,2]}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { choices = new[] { new { message = new { content } } } })
            };
        }
    }

    [Theory]
    [InlineData("up", 0, 2, "custom-model")]
    [InlineData("up", 0, 1, "custom-model")]
    [InlineData("down", 0, 2, "L1")]
    [InlineData("invalid", 0, 2, "custom-model")]
    [InlineData("up", 50, 2, "L1")]
    public async Task CustomProvider_ProtectsKey_EnforcesQuotaAndRecordsActualModel(
        string mode, int used, int count, string expected)
    {
        var (db, author, post) = await CreateThreadAsync(count);
        await using var database = db;
        using var handler = new FakeModel(mode);
        var client = new CustomAiClient(handler);
        var credentials = new AiCredentials(db, new EphemeralDataProtectionProvider(), client);
        var config = GenieTestFactory.Configuration(new() { ["Genie:Agent:Enabled"] = "true", ["Genie:Model:ChatDeployment"] = "school-model" });
        var jobs = new RecordingJobClient();
        var planner = new AiReplyPlanner(db, new GenieAgentSweepJob(db, jobs, TimeProvider.System, config),
            jobs, TimeProvider.System, NullLogger<AiReplyPlanner>.Instance);
        var controller = new AiPreferencesController(db, planner, credentials, TimeProvider.System)
            { ControllerContext = Controller(author.Id).ControllerContext };
        var input = new AiCredentialRequest { BaseUrl = "https://example.org/v1", Model = "custom-model", ApiKey = Secret };
        Assert.IsType<NoContentResult>(await controller.Store(input, Ct));
        Assert.NotNull(author.AiApiKeyCipher);
        Assert.DoesNotContain(Secret, author.AiApiKeyCipher);
        author.AiProvider = AiProvider.Custom;
        author.AiDailyQuotaDate = DateOnly.FromDateTime(DateTime.Now);
        author.AiDailyQuotaUsed = used;
        await db.SaveChangesAsync();
        var preference = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(await controller.Get(Ct)).Value);
        Assert.DoesNotContain(Secret, preference);
        Assert.DoesNotContain(author.AiApiKeyCipher, preference);
        var providers = new AiReplyGenerator(db, TimeProvider.System, credentials, client, config);
        var school = new RecordingGenerator();
        var agent = new GenieAgentJob(db, new KeywordConceptRetriever(db), new FixedConfidence(1), school,
            config, NullLogger<GenieAgentJob>.Instance, providers);
        if (used == 50)
            Assert.IsType<ConflictObjectResult>(await Controller(author.Id).Trigger(post.Id, agent, new RecordingJobClient(), Ct));
        await agent.RunAsync(post.Id, post.AiPlanId, Ct);
        var detail = await new BoardService(db).GetPostAsync(author.Id, post.Id, Ct);
        var reply = Assert.Single(detail!.Comments);
        Assert.Equal(AiReplyState.Answered, detail.Post.AiReplyState);
        Assert.Equal(expected, reply.AiModelName);
        Assert.Equal(AuthorType.Ai, reply.AuthorType);
        Assert.False(string.IsNullOrWhiteSpace(reply.Content));
        Assert.DoesNotContain(Secret, JsonSerializer.Serialize(detail));
        Assert.Equal(used == 50 ? 1 : 2, handler.Calls);
        Assert.Equal(0, school.Calls);
        Assert.Equal(used == 50 ? used : 1, (await db.Users.AsNoTracking().SingleAsync()).AiDailyQuotaUsed);
        if (used == 50) Assert.Contains("配额", detail.Post.AiReplySkipReason);
        Assert.IsType<ConflictObjectResult>(await controller.Patch(post.Id, new AiReplyPatch(), Ct));
        Assert.IsType<NoContentResult>(await controller.Delete(Ct));
        var cleared = await db.Users.AsNoTracking().SingleAsync();
        Assert.Null(cleared.AiApiKeyCipher);
        Assert.Equal(AiProvider.School, cleared.AiProvider);
    }

    [Fact]
    public async Task SchoolProvider_IgnoresStoredCustomCredential()
    {
        var (db, author, post) = await CreateThreadAsync(2);
        await using var database = db;
        using var handler = new FakeModel("up");
        var client = new CustomAiClient(handler);
        var credentials = new AiCredentials(db, new EphemeralDataProtectionProvider(), client);
        var controller = new AiPreferencesController(db, null!, credentials, TimeProvider.System)
            { ControllerContext = Controller(author.Id).ControllerContext };
        var input = new AiCredentialRequest { BaseUrl = "https://example.org/v1", Model = "custom-model", ApiKey = Secret };
        Assert.IsType<NoContentResult>(await controller.Store(input, Ct));
        author.AiProvider = AiProvider.School;
        await db.SaveChangesAsync();
        var config = GenieTestFactory.Configuration(new() { ["Genie:Agent:Enabled"] = "true", ["Genie:Model:ChatDeployment"] = "school-model" });
        var providers = new AiReplyGenerator(db, TimeProvider.System, credentials, client, config);
        var school = new RecordingGenerator();
        var agent = new GenieAgentJob(db, new KeywordConceptRetriever(db), new FixedConfidence(0.1), school,
            config, NullLogger<GenieAgentJob>.Instance, providers);

        await agent.RunAsync(post.Id, post.AiPlanId, Ct);

        var reply = Assert.Single((await new BoardService(db).GetPostAsync(author.Id, post.Id, Ct))!.Comments);
        Assert.Equal("school-model", reply.AiModelName);
        Assert.True(reply.IsAIAnswer);
        Assert.Equal(0.1, reply.Confidence);
        Assert.Equal(1, school.Calls);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task CredentialFailure_DoesNotEchoExceptionOrPersistSecret()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "probe@test.com");
        using var handler = new FakeModel("reject");
        var credentials = new AiCredentials(db, new EphemeralDataProtectionProvider(), new CustomAiClient(handler));
        var controller = new AiPreferencesController(db, null!, credentials, TimeProvider.System)
            { ControllerContext = Controller(user.Id).ControllerContext };
        foreach (var url in new[] { "http://example.org", "https://127.0.0.1", "https://example.org/v1" })
        {
            var result = await controller.Store(new AiCredentialRequest { BaseUrl = url, Model = "test", ApiKey = Secret }, Ct);
            Assert.DoesNotContain(Secret, JsonSerializer.Serialize(Assert.IsType<BadRequestObjectResult>(result).Value));
        }
        Assert.Equal(1, handler.Calls);
        Assert.Null((await db.Users.SingleAsync()).AiApiKeyCipher);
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
        var config = GenieTestFactory.Configuration(new() { ["Genie:Agent:Enabled"] = "true", ["Genie:AgentGenerationTimeoutMs"] = timeoutMs.ToString() });
        IConfidenceCalculator calculator = confidence is double value
            ? new FixedConfidence(value)
            : new WeightedConfidenceCalculator(config);
        var client = new CustomAiClient(new FakeModel("reject"));
        var credentials = new AiCredentials(db, new EphemeralDataProtectionProvider(), client);
        return new GenieAgentJob(db, new KeywordConceptRetriever(db), calculator, generator, config,
            NullLogger<GenieAgentJob>.Instance, new AiReplyGenerator(db, TimeProvider.System, credentials, client, config));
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
        bool usesExternalModel = true) : IAnswerGenerator
    {
        public int Calls { get; private set; }
        public bool UsesExternalModel => usesExternalModel;

        public Task<GeneratedAnswer> GenerateAsync(string question, IReadOnlyList<RetrievedPost> context,
            CancellationToken cancellationToken)
        {
            Calls++;
            return run?.Invoke(cancellationToken) ?? Task.FromResult(new GeneratedAnswer("模型回答", true,
                context.Select(p => p.PostId).ToArray()));
        }
    }
}
