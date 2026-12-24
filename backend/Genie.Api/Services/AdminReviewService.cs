using Genie.Api.Data;
using Genie.Api.DTOs.Admin;
using Genie.Api.Enums;
using Genie.Api.Services.Genie;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

/// <summary>
/// 管理员复核服务（C11 / C8）：管理员仅能处理被举报后进队列（ReviewStatus=Pending）的 AI 回答，
/// 通过 = 恢复可见，驳回 = 软删除（IsHidden + Rejected，保留负样本）。
/// 管理员权限每次查库校验，不依赖 JWT 中的 role claim（避免降权滞后）。
/// </summary>
public interface IAdminReviewService
{
    Task<ReviewQueuePageResponse> ListPendingAsync(Guid requesterId, int page, int pageSize,
        CancellationToken cancellationToken);

    Task<bool> PassAsync(Guid requesterId, Guid commentId, CancellationToken cancellationToken);
    Task<bool> RejectAsync(Guid requesterId, Guid commentId, CancellationToken cancellationToken);
}

public class AdminReviewService : IAdminReviewService
{
    private readonly GenieDbContext _db;

    public AdminReviewService(GenieDbContext db) => _db = db;

    private async Task EnsureAdminAsync(Guid requesterId, CancellationToken cancellationToken)
    {
        var isAdmin = await _db.Users
            .AnyAsync(user => user.Id == requesterId && user.Role == UserRole.Admin, cancellationToken);
        if (!isAdmin)
            throw new UnauthorizedAccessException("需要管理员权限");
    }

    public async Task<ReviewQueuePageResponse> ListPendingAsync(Guid requesterId, int page, int pageSize,
        CancellationToken cancellationToken)
    {
        await EnsureAdminAsync(requesterId, cancellationToken);
        page = Math.Clamp(page, 1, 10000);
        pageSize = Math.Clamp(pageSize, 1, 50);

        var query = _db.Comments
            .Where(comment => comment.IsAIAnswer
                && !comment.IsGenieGuidance
                && comment.ReviewStatus == ReviewStatus.Pending)
            .OrderBy(comment => comment.CreatedAt);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(comment => new ReviewQueueItemResponse
            {
                CommentId = comment.Id,
                AuthorType = comment.AuthorType,
                AiModelName = comment.AiModelName,
                Content = comment.Content,
                Confidence = comment.Confidence,
                NegativeCount = comment.NegativeCount,
                ReviewStatus = comment.ReviewStatus,
                IsHidden = comment.IsHidden,
                AnswerCreatedAt = comment.CreatedAt,
                PostId = comment.Post.Id,
                PostTitle = comment.Post.Title,
                BoardId = comment.Post.BoardId ?? Guid.Empty,
                CourseName = comment.Post.BoardId == null ? "学习交流区" : comment.Post.Board!.CourseOffering.Name
            })
            .ToListAsync(cancellationToken);

        // 首条反馈时间单独查：SQLite EF 提供程序不支持对 DateTimeOffset 做 Min 聚合，
        // 故先把本页反馈行物化到内存再取最小时间（每页 ≤50 条，量级可控）。
        var ids = items.Select(item => item.CommentId).ToList();
        if (ids.Count > 0)
        {
            var feedbacks = await _db.GenieCommentFeedbacks
                .Where(feedback => ids.Contains(feedback.CommentId))
                .Select(feedback => new { feedback.CommentId, feedback.CreatedAt })
                .ToListAsync(cancellationToken);
            var firstFeedback = feedbacks
                .GroupBy(feedback => feedback.CommentId)
                .ToDictionary(group => group.Key, group => group.Min(f => f.CreatedAt));
            foreach (var item in items)
                if (firstFeedback.TryGetValue(item.CommentId, out var at))
                    item.FirstFeedbackAt = at;
        }

        return new ReviewQueuePageResponse
        {
            Items = items,
            Total = total,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<bool> PassAsync(Guid requesterId, Guid commentId, CancellationToken cancellationToken)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        await EnsureAdminAsync(requesterId, cancellationToken);
        var answer = await _db.Comments.Include(c => c.Post)
            .FirstOrDefaultAsync(comment => comment.Id == commentId
                && comment.IsAIAnswer
                && !comment.IsGenieGuidance
                && comment.ReviewStatus == ReviewStatus.Pending, cancellationToken);
        if (answer is null)
            return false;

        answer.ReviewStatus = ReviewStatus.Passed;
        answer.IsHidden = false;
        var guidance = await _db.Comments.FirstOrDefaultAsync(c => c.PostId == answer.PostId && c.IsGenieGuidance &&
            c.Content == GenieCommentFeedbackService.HiddenNotice, cancellationToken);
        if (guidance != null)
        {
            _db.Comments.Remove(guidance);
            answer.Post.ReplyCount = Math.Max(0, answer.Post.ReplyCount - 1);
        }
        ModerationService.Log(_db, requesterId, "通过 AI 回答", commentId, answer.Post.Title);
        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> RejectAsync(Guid requesterId, Guid commentId, CancellationToken cancellationToken)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);
        await EnsureAdminAsync(requesterId, cancellationToken);
        var answer = await _db.Comments.Include(c => c.Post)
            .FirstOrDefaultAsync(comment => comment.Id == commentId
                && comment.IsAIAnswer
                && !comment.IsGenieGuidance
                && comment.ReviewStatus == ReviewStatus.Pending, cancellationToken);
        if (answer is null)
            return false;

        // 软删除：保留行数据作为负样本，仅标记驳回并隐藏（design §2.4 BR10）。
        answer.ReviewStatus = ReviewStatus.Rejected;
        answer.IsHidden = true;
        var guidance = await _db.Comments.FirstOrDefaultAsync(c => c.PostId == answer.PostId && c.IsGenieGuidance &&
            c.Content == GenieCommentFeedbackService.HiddenNotice, cancellationToken);
        if (guidance != null)
            guidance.Content = "这条 Genie 回答未通过复核。请同学或助教协助解答原帖。";
        ModerationService.Log(_db, requesterId, "驳回 AI 回答", commentId, answer.Post.Title);
        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return true;
    }
}
