using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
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
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Genie.Api.Tests;

public class AiReplyTests
{
    private sealed class Jobs : IBackgroundJobClient
    {
        public List<(Job Job, IState State)> Added { get; } = [];
        public List<string> Deleted { get; } = [];
        public string Create(Job job, IState state)
        {
            Added.Add((job, state));
            return Added.Count.ToString();
        }
        public bool ChangeState(string jobId, IState state, string expectedState)
        {
            Deleted.Add(jobId);
            return true;
        }
    }

    private static ClaimsPrincipal Principal(Guid id) =>
        new(new ClaimsIdentity([new Claim("sub", id.ToString())], "test"));

    [Fact]
    public async Task Hangfire_ImmediateJobWritesOnce_AndReplacementCancelsDelayedJob()
    {
        var connection = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
        await using var keeper = new SqliteConnection(connection);
        await keeper.OpenAsync();
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["Genie:Agent:Enabled"] = "true";
        var services = builder.Services;
        builder.Logging.ClearProviders();
        services.AddDbContext<GenieDbContext>(o => o.UseSqlite(connection));
        services.AddHangfire(c => c.UseInMemoryStorage());
        services.AddHangfireServer(o => o.WorkerCount = 1);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddHttpClient();
        services.AddScoped<AiCredentials>();
        services.AddScoped<CustomAiClient>();
        services.AddScoped<AiReplyGenerator>();
        services.AddScoped<AiReplyPlanner>();
        services.AddScoped<GenieAgentSweepJob>();
        services.AddScoped<GenieAgentJob>();
        services.AddScoped<IConfidenceCalculator, WeightedConfidenceCalculator>();
        services.AddKeyedScoped<IConceptRetriever, KeywordConceptRetriever>(GenieAgentJob.GeneratorKey);
        services.AddKeyedScoped<IAnswerGenerator, ExtractiveAnswerGenerator>(GenieAgentJob.GeneratorKey);
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GenieDbContext>();
        await db.Database.EnsureCreatedAsync();
        var author = await TestDb.CreateUserAsync(db, "queue@test.com");
        var planner = scope.ServiceProvider.GetRequiredService<AiReplyPlanner>();
        var post = new Post { AuthorId = author.Id, Title = "问题", CreatedAt = DateTime.Now.AddMinutes(-3) };
        db.Posts.Add(post);
        await planner.SaveAsync(author, [post], default);
        var scheduled = post.AiJobId;
        Assert.NotNull(scheduled);
        post.AiReplyDelayMinutes = 1;
        await planner.SaveAsync(author, [post], default);
        using var storage = scope.ServiceProvider.GetRequiredService<JobStorage>().GetConnection();
        Assert.Equal("Deleted", storage.GetStateData(scheduled).Name);
        Assert.Equal("Enqueued", storage.GetStateData(post.AiJobId).Name);
        await host.StartAsync();
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!await db.Comments.AnyAsync(timeout.Token)) await Task.Delay(100, timeout.Token);
            await scope.ServiceProvider.GetRequiredService<GenieAgentSweepJob>().SweepAsync(default);
            Assert.Equal(AuthorType.Guidance, (await db.Comments.SingleAsync()).AuthorType);
            Assert.Equal(AiReplyState.Answered, (await db.Posts.AsNoTracking().SingleAsync()).AiReplyState);
        }
        finally { await host.StopAsync(); }
    }

    [Fact]
    public async Task DisabledByDefault_SkipsPublicationRestoreSweepManualTriggerAndQueuedJobs()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "disabled@test.com");
        var jobs = new Jobs();
        var config = GenieTestFactory.Configuration();
        var clock = TimeProvider.System;
        var sweep = new GenieAgentSweepJob(db, jobs, clock, config);
        var planner = new AiReplyPlanner(db, sweep, jobs, clock, NullLogger<AiReplyPlanner>.Instance);
        var boards = new BoardService(db, planner);
        var post = await boards.PublishAsync(user.Id, new CreatePostRequest
        {
            Zone = PostZone.QnA, Title = "问题", Content = "请教", AiReplyEnabled = true, AiReplyDelayMinutes = 0
        }, default);
        Assert.Null(post.AiReplyDueAt);
        Assert.Equal(AiReplyState.Skipped, post.AiReplyState);
        Assert.Empty(jobs.Added);

        var old = new Post { AuthorId = user.Id, Title = "旧帖", Zone = PostZone.QnA,
            CreatedAt = DateTime.Now.AddHours(-2), AiPlanId = Guid.NewGuid(),
            AiReplyDueAt = DateTime.Now.AddHours(-1), AiJobId = "old" };
        db.Posts.Add(old);
        await db.SaveChangesAsync();
        await planner.RestoreInMemoryQueueAsync(default);
        await sweep.SweepAsync(default);
        var agent = new GenieAgentJob(db, new KeywordConceptRetriever(db), new WeightedConfidenceCalculator(config),
            new ExtractiveAnswerGenerator(), config, NullLogger<GenieAgentJob>.Instance,
            new AiReplyGenerator(db, clock, null!, null!, config));
        Assert.Equal(GenieTriggerState.Ineligible, await agent.GetTriggerStateAsync(old.Id, user.Id, default));
        await agent.RunAsync(old.Id, old.AiPlanId, default);
        await agent.RunAsync(old.Id, default);
        Assert.Empty(jobs.Added);
        Assert.Empty(db.GenieAgentRuns);
        Assert.Empty(db.Comments);
        Assert.Equal("old", (await db.Posts.AsNoTracking().SingleAsync(p => p.Id == old.Id)).AiJobId);

        db.Comments.Add(new Comment { PostId = old.Id, IsAIAnswer = true, Content = "历史回答" });
        db.Comments.Add(new Comment { PostId = old.Id, IsGenieGuidance = true, Content = "历史引导" });
        await db.SaveChangesAsync();
        await boards.CreateCommentAsync(user.Id, old.Id, new CreateCommentRequest { Content = "人工回复" }, default);
        var detail = await boards.GetPostAsync(user.Id, old.Id, default);
        Assert.Equal(1, detail!.Post.ReplyCount);
        Assert.Empty(jobs.Deleted);
        var reply = Assert.Single(detail.Comments);
        Assert.Equal(user.Id, reply.AuthorId);
        Assert.Equal(user.Nickname, reply.AuthorNickname);
        Assert.Equal(3, await db.Comments.CountAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Http_ValidatesAllThreeDelayInputsAndRejectsPrompt(bool enabled)
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "http@test.com");
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["Genie:Agent:Enabled"] = enabled.ToString();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(PostsController).Assembly)
            .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IBackgroundJobClient>(new Jobs());
        builder.Services.AddScoped<GenieAgentSweepJob>();
        builder.Services.AddScoped<AiReplyPlanner>();
        builder.Services.AddScoped<IBoardService, BoardService>();
        builder.Services.AddScoped<AiCredentials>();
        builder.Services.AddScoped<CustomAiClient>();
        builder.Services.AddHttpClient();
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.Use(async (ctx, next) => { ctx.User = Principal(user.Id); await next(); });
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        static StringContent Json(string value) => new(value, System.Text.Encoding.UTF8, "application/json");
        const string preferences = "/api/users/me/ai-preference";
        using var settings = JsonDocument.Parse(await http.GetStringAsync(preferences));
        var data = settings.RootElement;
        Assert.Equal(enabled, data.GetProperty("AgentEnabled").GetBoolean());
        var modelOnly = await http.PutAsync(preferences, Json("""{"AiProvider":"School"}"""));
        Assert.Equal(HttpStatusCode.NoContent, modelOnly.StatusCode);
        Assert.True(data.GetProperty("AiReplyDefaultEnabled").GetBoolean());
        Assert.Equal(30, data.GetProperty("AiReplyDelayMinutes").GetInt32());
        Assert.Equal("School", data.GetProperty("AiProvider").GetString());
        Assert.False(data.GetProperty("HasCustomCredential").GetBoolean());
        Assert.Equal(50, data.GetProperty("DailyQuota").GetProperty("Limit").GetInt32());
        foreach (var minutes in new[] { "0", "1", "120", "-1", "121", "0.5", "\"1\"" })
        {
            var valid = minutes is "0" or "1" or "120";
            var put = await http.PutAsync(preferences, Json($$"""
                {"aiReplyDefaultEnabled":true,"aiReplyDelayMinutes":{{minutes}},"aiProvider":"School"}
                """));
            Assert.Equal(valid ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest, put.StatusCode);
            var published = await http.PostAsync("/api/posts", Json($$"""
                {"title":"求助","zone":"QnA","content":"问题","aiReplyDelayMinutes":{{minutes}}}
                """));
            if (valid) published.EnsureSuccessStatusCode();
            else Assert.Equal(HttpStatusCode.BadRequest, published.StatusCode);
            var post = await db.Posts.AsNoTracking().OrderByDescending(p => p.CreatedAt).FirstAsync();
            if (valid && enabled) Assert.Equal(post.CreatedAt.AddMinutes(int.Parse(minutes)), post.AiReplyDueAt);
            if (!enabled)
            {
                Assert.Null(post.AiReplyDueAt);
                Assert.Equal(30, user.AiReplyDelayMinutes);
            }
            var patch = await http.PatchAsync($"/api/posts/{post.Id}/ai-reply",
                Json($$"""{"aiReplyDelayMinutes":{{minutes}}}"""));
            Assert.Equal(valid ? HttpStatusCode.NoContent : HttpStatusCode.BadRequest, patch.StatusCode);
        }
        var invalid = await http.PostAsync("/api/posts", Json("""{"title":"a","content":"b","prompt":"other"}"""));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        await app.StopAsync();
    }

    [Fact]
    public async Task Restart_RestoresOriginalDueDateWithoutDeletingReusedJobIds()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "restart@test.com");
        var due = DateTime.Now.AddMinutes(5);
        db.Posts.Add(new Post { AiPlanId = Guid.NewGuid(), AuthorId = user.Id, Title = "恢复",
            AiReplyDueAt = due, AiJobId = "42" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var jobs = new Jobs();
        var clock = TimeProvider.System;
        var planner = new AiReplyPlanner(db, new GenieAgentSweepJob(db, jobs, clock,
            GenieTestFactory.Configuration(new() { ["Genie:Agent:Enabled"] = "true" })), jobs, clock,
            NullLogger<AiReplyPlanner>.Instance);
        await planner.RestoreInMemoryQueueAsync(default);
        Assert.Empty(jobs.Deleted);
        Assert.IsType<ScheduledState>(Assert.Single(jobs.Added).State);
        var post = await db.Posts.AsNoTracking().SingleAsync();
        Assert.Equal(due, post.AiReplyDueAt);
        Assert.Equal("1", post.AiJobId);
    }

    [Fact]
    public async Task Replan_InheritsOverrides_CancelsStaleJobs_AndStopsAfterHumanReply()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "schedule@test.com");
        var jobs = new Jobs();
        var clock = TimeProvider.System;
        var planner = new AiReplyPlanner(db, new GenieAgentSweepJob(db, jobs, clock,
            GenieTestFactory.Configuration(new() { ["Genie:Agent:Enabled"] = "true" })), jobs, clock,
            NullLogger<AiReplyPlanner>.Instance);
        var boards = new BoardService(db, planner);
        var post = await boards.PublishAsync(user.Id, new CreatePostRequest { Zone = PostZone.QnA, Title = "问答", Content = "内容" }, default);
        var first = Assert.Single(jobs.Added);
        Assert.IsType<ScheduledState>(first.State);
        var controller = new AiPreferencesController(db, planner, null!, clock)
        {
            ControllerContext = new() { HttpContext = new DefaultHttpContext { User = Principal(user.Id) } }
        };
        var request = new AiPreferenceRequest
        {
            AiProvider = AiProvider.School, AiReplyDefaultEnabled = false, AiReplyDelayMinutes = 120
        };
        Assert.IsType<NoContentResult>(await controller.Put(request, default));
        Assert.Equal("1", Assert.Single(jobs.Deleted));
        Assert.Null((await db.Posts.AsNoTracking().SingleAsync()).AiReplyDueAt);
        Assert.IsType<NoContentResult>(await controller.Patch(post.Id,
            new AiReplyPatch { AiReplyEnabled = true, AiReplyDelayMinutes = 0 }, default));
        Assert.IsType<EnqueuedState>(jobs.Added.Last().State);
        var config = GenieTestFactory.Configuration(new() { ["Genie:Agent:Enabled"] = "true" });
        var agent = new GenieAgentJob(db, new KeywordConceptRetriever(db), new WeightedConfidenceCalculator(config),
            new ExtractiveAnswerGenerator(), config, NullLogger<GenieAgentJob>.Instance,
            new AiReplyGenerator(db, clock, null!, null!, config));
        await agent.RunAsync(post.Id, (Guid)first.Job.Args[1], default);
        Assert.Empty(db.Comments);
        await controller.Patch(post.Id, new AiReplyPatch { AiReplyDelayMinutes = null }, default);
        var current = await db.Posts.AsNoTracking().SingleAsync();
        Assert.Equal(post.CreatedAt.AddMinutes(120), current.AiReplyDueAt);
        Assert.True(current.AiReplyEnabled);
        controller.HttpContext.User = Principal(Guid.NewGuid());
        Assert.IsType<ForbidResult>(await controller.Patch(post.Id, new AiReplyPatch(), default));
        await boards.CreateCommentAsync(user.Id, post.Id, new CreateCommentRequest { Content = "已解决" }, default);
        await agent.RunAsync(post.Id, current.AiPlanId, default);
        Assert.Equal(AuthorType.Human, (await db.Comments.SingleAsync()).AuthorType);
        Assert.Equal(AiReplyState.Skipped, (await db.Posts.AsNoTracking().SingleAsync()).AiReplyState);
        Assert.Contains("3", jobs.Deleted);
    }
}
