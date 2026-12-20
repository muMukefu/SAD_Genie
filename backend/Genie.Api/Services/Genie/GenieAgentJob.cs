using System.Diagnostics;
using System.Text.Json;
using Genie.Api.Data;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Models;
using Hangfire;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public enum GenieTriggerState
{
    NotFound,
    Ineligible,
    QuotaExceeded,
    Ready
}

public sealed class GenieAgentJob(
    GenieDbContext db,
    [FromKeyedServices(GenieAgentJob.GeneratorKey)] IConceptRetriever retriever,
    IConfidenceCalculator confidenceCalculator,
    [FromKeyedServices(GenieAgentJob.GeneratorKey)] IAnswerGenerator generator,
    IConfiguration configuration,
    ILogger<GenieAgentJob> logger,
    AiReplyGenerator providers)
{
    public const string GeneratorKey = "GenieAgent";
    private const string Guidance = "Genie 暂时无法提供有依据的回答，建议向同学或助教求助。";
    private static readonly JsonSerializerOptions CitationJson = new(JsonSerializerDefaults.Web);

    public async Task<GenieTriggerState> GetTriggerStateAsync(Guid postId, Guid userId,
        CancellationToken cancellationToken)
    {
        // 用 404 避免向其他用户透露帖子的存在。受限旧帖仍需有效选课。
        var authorPosts = db.Posts.Where(post => post.AuthorId == userId && post.Id == postId);
        if (!await VisibleToAuthor(db, authorPosts).AnyAsync(cancellationToken))
            return GenieTriggerState.NotFound;

        if (!await EligiblePosts(db).AnyAsync(post => post.Id == postId, cancellationToken))
            return GenieTriggerState.Ineligible;
        return await providers.ExhaustedAsync(userId, generator.UsesExternalModel, cancellationToken)
            ? GenieTriggerState.QuotaExceeded : GenieTriggerState.Ready;
    }

    internal Task<Guid?> CurrentPlanAsync(Guid postId, CancellationToken ct) =>
        EligiblePosts(db).Where(p => p.Id == postId).Select(p => (Guid?)p.AiPlanId).SingleOrDefaultAsync(ct);

    [DisableConcurrentExecution("genie-agent:{0}", 30)]
    public Task RunAsync(Guid postId, CancellationToken cancellationToken) =>
        ExecuteAsync(postId, null, cancellationToken);

    [DisableConcurrentExecution("genie-agent:{0}", 30)]
    public Task RunAsync(Guid postId, Guid planId, CancellationToken cancellationToken) =>
        ExecuteAsync(postId, planId, cancellationToken);

    private async Task ExecuteAsync(Guid postId, Guid? planId, CancellationToken cancellationToken)
    {
        var run = new GenieAgentRun { StartedAtUtc = DateTime.UtcNow };
        db.GenieAgentRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            if (await ProcessAsync(postId, planId, run, cancellationToken))
                return;

            run.Outcome = GenieAgentOutcome.Superseded;
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RecordFailureAsync(run, GenieAgentOutcome.Cancelled);
            throw;
        }
        catch (Exception)
        {
            await RecordFailureAsync(run, GenieAgentOutcome.Failed);
            if (planId.HasValue)
                await db.Posts.Where(p => p.Id == postId && p.AiPlanId == planId && p.AiReplyState == AiReplyState.Waiting)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.AiReplyState, AiReplyState.Failed)
                        .SetProperty(p => p.AiReplySkipReason, "GenerationFailed"), cancellationToken);
            throw;
        }
    }

    private async Task<bool> ProcessAsync(Guid postId, Guid? planId, GenieAgentRun run, CancellationToken cancellationToken)
    {
        var post = await EligiblePosts(db)
            .Where(post => post.Id == postId && (planId == null || post.AiPlanId == planId))
            .Select(post => new
            {
                post.AiPlanId,
                post.AuthorId,
                post.Title,
                post.Content,
                post.TeachingWeek,
                LegacyCourse = (Guid?)post.Board!.CourseOfferingId,
                Tags = post.Tags.Select(t => new { t.CourseOfferingId, t.CourseOffering.Name }).ToList(),
                LegacyName = post.Board!.CourseOffering.Name
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (post is null)
            return false;

        var question = $"{post.Title}\n{post.Content}";
        var topK = Math.Clamp(configuration.GetValue("Genie:RetrievalTopK", 5), 2, 20);
        var courseIds = post.LegacyCourse is Guid legacy ? new[] { legacy }
            : post.Tags.Select(t => t.CourseOfferingId).ToArray();
        var matches = await retriever.RetrieveAsync(post.AuthorId, question, courseIds, topK,
            cancellationToken, excludedPostId: postId);
        var evidence = matches.Where(item => item.PostId != Guid.Empty && item.PostId != postId
                && !string.IsNullOrWhiteSpace(item.Content))
            .DistinctBy(item => item.PostId)
            .Take(3)
            .ToArray();
        run.EvidenceCount = evidence.Length;

        var confidence = confidenceCalculator.Calculate(question, evidence, evidence.Length > 0).Total;
        var configuredThreshold = configuration.GetValue("Genie:ConceptThreshold", 0.7);
        var threshold = double.IsFinite(configuredThreshold) ? Math.Clamp(configuredThreshold, 0.7, 1) : 0.7;

        string? model = null, warning = null;
        GeneratedAnswer? answer = null;
        var outcome = GenieAgentOutcome.InsufficientEvidence;
        if (evidence.Length >= 2 && double.IsFinite(confidence) && confidence >= threshold)
        {
            var labels = post.LegacyName ?? string.Join("、", post.Tags.Select(t => t.Name));
            var context = $"课程标签：{labels}\n教学周：{post.TeachingWeek?.ToString() ?? "未提供"}";
            var prompt = $"{question}\n\n{context}";
            var watch = Stopwatch.StartNew();
            (answer, model, warning) = await providers.GenerateAsync(post.AuthorId, prompt, evidence,
                generator, run, cancellationToken);
            run.GenerationTimeMs = (int)watch.ElapsedMilliseconds;
            outcome = GenieAgentOutcome.EmptyAnswer;
        }

        var content = answer?.Answer.Trim() ?? string.Empty;
        var citations = evidence.Where(item => answer?.CitedPostIds?.Contains(item.PostId) ?? true)
            .Select(item => new GeniePostCitation(item.PostId, item.Title,
                $"/api/posts/{item.PostId}")).ToArray();
        var hasAnswer = content.Length > 0 && citations.Length >= 2;
        var comment = new Comment
        {
            PostId = postId,
            Content = hasAnswer ? content[..Math.Min(content.Length, 2000)] : Guidance,
            AuthorType = hasAnswer ? AuthorType.Ai : AuthorType.Guidance,
            AiModelName = hasAnswer ? model : null,
            IsAIAnswer = hasAnswer,
            IsGenieGuidance = !hasAnswer,
            Confidence = double.IsFinite(confidence) ? Math.Clamp(confidence, 0, 1) : null,
            AISources = hasAnswer ? JsonSerializer.Serialize(citations, CitationJson) : null,
            AILevel = hasAnswer ? (answer!.UsedModel ? AILevel.L2_Model : AILevel.L1_Rule) : null
        };

        // 与人工评论使用相同的帖子更新顺序。在拿到写锁后重查资格，跳过时回滚计数。
        var completedPlan = Guid.NewGuid();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await db.Posts.Where(p => p.Id == postId && !p.HasHumanReply && p.AiPlanId == post.AiPlanId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.ReplyCount, post => post.ReplyCount + 1),
                cancellationToken);
        if (updated == 0 || !await EligiblePosts(db).AnyAsync(post => post.Id == postId, cancellationToken))
            return false;

        await db.Posts.Where(p => p.Id == postId).ExecuteUpdateAsync(s => s
            .SetProperty(p => p.AiReplyState, AiReplyState.Answered)
            .SetProperty(p => p.AiPlanId, completedPlan)
            .SetProperty(p => p.AiJobId, (string?)null)
            .SetProperty(p => p.AiReplyDueAt, (DateTime?)null)
            .SetProperty(p => p.AiReplySkipReason, warning), cancellationToken);
        db.Comments.Add(comment);
        run.Outcome = hasAnswer ? GenieAgentOutcome.Answered : outcome;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task RecordFailureAsync(GenieAgentRun run, GenieAgentOutcome outcome)
    {
        // ProcessAsync 已退出事务。直接更新日志，避免重试提交失败时留下的实体。
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            await db.GenieAgentRuns.Where(item => item.Id == run.Id && item.Outcome == GenieAgentOutcome.Running)
                .ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.Outcome, outcome)
                    .SetProperty(item => item.EvidenceCount, run.EvidenceCount)
                    .SetProperty(item => item.ModelAttempted, run.ModelAttempted)
                    .SetProperty(item => item.GenerationTimeMs, run.GenerationTimeMs), timeout.Token);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "无法记录 Genie 执行结果。RunId: {RunId}", run.Id);
        }
    }

    internal static IQueryable<Post> EligiblePosts(GenieDbContext db) => VisibleToAuthor(db, db.Posts)
        .Where(post => post.Zone == PostZone.QnA && post.AiReplyState != AiReplyState.Answered
            && !post.HasHumanReply && (post.AiReplyEnabled ?? post.Author.AiReplyDefaultEnabled)
            && !post.Comments.Any(comment => comment.IsAIAnswer || comment.IsGenieGuidance || comment.AuthorId != null));

    private static IQueryable<Post> VisibleToAuthor(GenieDbContext db, IQueryable<Post> posts) =>
        posts.Where(post => post.BoardId == null || db.Enrollments.Any(enrollment => enrollment.UserId == post.AuthorId
            && enrollment.CourseOfferingId == post.Board!.CourseOfferingId
            && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active));
}
