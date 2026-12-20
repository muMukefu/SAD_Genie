using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public sealed class GenieCommentFeedbackService(GenieDbContext db)
{
    public const double LowConfidenceThreshold = 0.70;
    internal const string HiddenNotice = "这条 Genie 回答已隐藏并等待复核。请同学或助教协助解答原帖。";
    public const double HighConfidenceThreshold = 0.85;

    public async Task<bool> SubmitAsync(Guid commentId, Guid userId, GenieNegativeFeedbackKind kind,
        CancellationToken cancellationToken)
    {
        // SQLite 在事务开始时串行化写入，去重、计数与求助引导一起提交。
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var answer = await db.Comments
            .Where(comment => comment.Id == commentId && comment.IsAIAnswer && !comment.IsGenieGuidance)
            .Where(comment => comment.Post.BoardId == null || db.Enrollments.Any(enrollment => enrollment.UserId == userId
                && enrollment.CourseOfferingId == comment.Post.Board!.CourseOfferingId
                && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active))
            .SingleOrDefaultAsync(cancellationToken);
        if (answer is null || answer.ReviewStatus == ReviewStatus.Rejected)
            return false;

        var alreadySubmitted = await db.GenieCommentFeedbacks.AnyAsync(
            feedback => feedback.CommentId == commentId && feedback.UserId == userId, cancellationToken);
        if (alreadySubmitted)
            return true;

        db.GenieCommentFeedbacks.Add(new GenieCommentFeedback { CommentId = commentId, UserId = userId, Kind = kind });
        answer.NegativeCount++;
        answer.ReviewStatus = ReviewStatus.Pending;
        var threshold = (answer.Confidence ?? 0) switch
        {
            < LowConfidenceThreshold => 1,
            < HighConfidenceThreshold => 2,
            _ => 3
        };
        if (!answer.IsHidden && answer.NegativeCount >= threshold)
        {
            answer.IsHidden = true;
            if (threshold == 1)
                await AddHelpGuidanceAsync(answer.PostId, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task AddHelpGuidanceAsync(Guid postId, CancellationToken cancellationToken)
    {
        if (await db.Comments.AnyAsync(comment => comment.PostId == postId && comment.IsGenieGuidance, cancellationToken))
            return;

        db.Comments.Add(new Comment
        {
            PostId = postId,
            IsGenieGuidance = true,
            AuthorType = global::Genie.Api.Enums.AuthorType.Guidance,
            Content = HiddenNotice
        });
        await db.Posts.Where(post => post.Id == postId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(post => post.ReplyCount, post => post.ReplyCount + 1),
                cancellationToken);
    }
}
