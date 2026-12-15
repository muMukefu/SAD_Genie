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
    Ready
}

public sealed class GenieAgentJob(
    GenieDbContext db,
    [FromKeyedServices(GenieAgentJob.GeneratorKey)] IConceptRetriever retriever,
    IConfidenceCalculator confidenceCalculator,
    [FromKeyedServices(GenieAgentJob.GeneratorKey)] IAnswerGenerator generator,
    IConfiguration configuration,
    ILogger<GenieAgentJob> logger)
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

        return await EligiblePosts(db).AnyAsync(post => post.Id == postId, cancellationToken)
            ? GenieTriggerState.Ready
            : GenieTriggerState.Ineligible;
    }

    [DisableConcurrentExecution("genie-agent:{0}", 30)]
    public async Task RunAsync(Guid postId, CancellationToken cancellationToken)
    {
        var run = new GenieAgentRun { StartedAtUtc = DateTime.UtcNow };
        db.GenieAgentRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            if (await ProcessAsync(postId, run, cancellationToken))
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
            throw;
        }
    }

    private async Task<bool> ProcessAsync(Guid postId, GenieAgentRun run, CancellationToken cancellationToken)
    {
        var post = await EligiblePosts(db)
            .Where(post => post.Id == postId)
            .Select(post => new
            {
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

        GeneratedAnswer? answer = null;
        var outcome = GenieAgentOutcome.InsufficientEvidence;
        if (evidence.Length >= 2 && double.IsFinite(confidence) && confidence >= threshold)
        {
            var labels = post.LegacyName ?? string.Join("、", post.Tags.Select(t => t.Name));
            var context = $"课程标签：{labels}\n教学周：{post.TeachingWeek?.ToString() ?? "未提供"}";
            (answer, outcome) = await TryGenerateAsync(postId, $"{question}\n\n{context}", evidence, run,
                cancellationToken);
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
            IsAIAnswer = hasAnswer,
            IsGenieGuidance = !hasAnswer,
            Confidence = double.IsFinite(confidence) ? Math.Clamp(confidence, 0, 1) : null,
            AISources = hasAnswer ? JsonSerializer.Serialize(citations, CitationJson) : null,
            AILevel = hasAnswer ? (answer!.UsedModel ? AILevel.L2_Model : AILevel.L1_Rule) : null
        };

        // 与人工评论使用相同的帖子更新顺序。在拿到写锁后重查资格，跳过时回滚计数。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await db.Posts.Where(post => post.Id == postId && !post.HasHumanReply)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.ReplyCount, post => post.ReplyCount + 1),
                cancellationToken);
        if (updated == 0 || !await EligiblePosts(db).AnyAsync(post => post.Id == postId, cancellationToken))
            return false;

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
        .Where(post => post.Zone == PostZone.QnA && !post.HasHumanReply && !post.Author.AIDisabled
            && !post.Comments.Any(comment => comment.IsAIAnswer || comment.IsGenieGuidance || comment.AuthorId != null));

    private static IQueryable<Post> VisibleToAuthor(GenieDbContext db, IQueryable<Post> posts) =>
        posts.Where(post => post.BoardId == null || db.Enrollments.Any(enrollment => enrollment.UserId == post.AuthorId
            && enrollment.CourseOfferingId == post.Board!.CourseOfferingId
            && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active));

    private async Task<(GeneratedAnswer? Answer, GenieAgentOutcome Outcome)> TryGenerateAsync(Guid postId,
        string prompt, RetrievedPost[] evidence, GenieAgentRun run, CancellationToken cancellationToken)
    {
        var timeout = TimeSpan.FromMilliseconds(Math.Clamp(
            configuration.GetValue("Genie:AgentGenerationTimeoutMs", 8000), 1, 8000));
        using var generationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        generationCancellation.CancelAfter(timeout);
        run.ModelAttempted = generator.UsesExternalModel;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var answer = await generator.GenerateAsync(prompt, evidence, generationCancellation.Token)
                .WaitAsync(generationCancellation.Token);
            run.ModelAttempted |= answer.UsedModel;
            return (answer, GenieAgentOutcome.EmptyAnswer);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested &&
                                                 generationCancellation.IsCancellationRequested)
        {
            logger.LogWarning("Genie 生成超时，改为写入引导评论。PostId: {PostId}", postId);
            return (null, GenieAgentOutcome.GenerationTimedOut);
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("Genie 生成服务暂不可用，改为写入引导评论。PostId: {PostId}", postId);
            return (null, GenieAgentOutcome.GenerationUnavailable);
        }
        finally
        {
            run.GenerationTimeMs = (int)stopwatch.ElapsedMilliseconds;
        }
    }
}
