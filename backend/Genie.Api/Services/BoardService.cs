using System.Text.Json;
using Genie.Api.Data;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Genie;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

/// <summary>
/// 共享课程板块：发帖与评论。QnA 分区帖子是 Genie 概念问答（RAG）的检索语料。
/// </summary>
public enum DeleteCommentResult
{
    NotFound,
    Forbidden,
    Deleted
}

public interface IBoardService
{
    Task<PostsPageResponse?> GetPostsAsync(Guid userId, Guid boardId, PostZone? zone, int page, int pageSize,
        CancellationToken cancellationToken);
    Task<PostsPageResponse?> SearchPostsAsync(Guid userId, Guid boardId, string? search, int page, int pageSize,
        CancellationToken cancellationToken, PostZone? zone = null);
    Task<IReadOnlyList<BoardSummaryResponse>> GetMyBoardsAsync(Guid userId, CancellationToken cancellationToken);
    Task<PostResponse> CreatePostAsync(Guid userId, Guid boardId, CreatePostRequest request,
        CancellationToken cancellationToken);
    Task<PostDetailResponse?> GetPostAsync(Guid userId, Guid postId, CancellationToken cancellationToken);
    Task<CommentResponse> CreateCommentAsync(Guid userId, Guid postId, CreateCommentRequest request,
        CancellationToken cancellationToken);
    Task<LikeResponse> ToggleLikeAsync(Guid userId, Guid postId, CancellationToken cancellationToken);
    Task<bool> DeletePostAsync(Guid userId, Guid postId, CancellationToken cancellationToken);
    Task<DeleteCommentResult> DeleteCommentAsync(Guid userId, Guid commentId, CancellationToken cancellationToken);
}

public class BoardService : IBoardService
{
    private static readonly JsonSerializerOptions CitationJson = new(JsonSerializerDefaults.Web);
    private readonly GenieDbContext _db;

    public BoardService(GenieDbContext db) => _db = db;

    public async Task<PostsPageResponse?> GetPostsAsync(Guid userId, Guid boardId, PostZone? zone, int page,
        int pageSize, CancellationToken cancellationToken)
    {
        var board = await _db.CourseBoards.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == boardId, cancellationToken);
        if (board is null)
            return null;
        await EnsureEnrolledAsync(userId, board.CourseOfferingId, cancellationToken);

        var query = _db.Posts.AsNoTracking()
            .Where(post => post.BoardId == boardId && (zone == null || post.Zone == zone));
        var total = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(post => post.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(post => new PostResponse(post.Id, post.BoardId, post.Title, post.Content, post.Zone,
                post.TeachingWeek, post.ReplyCount, post.Author.Nickname, post.CreatedAt,
                _db.PostLikes.Count(like => like.PostId == post.Id),
                _db.PostLikes.Any(like => like.PostId == post.Id && like.UserId == userId), post.AuthorId,
                _db.PostFavorites.Any(favorite => favorite.PostId == post.Id && favorite.UserId == userId),
                _db.PostFavorites.Count(favorite => favorite.PostId == post.Id)))
            .ToListAsync(cancellationToken);

        return new PostsPageResponse(items, total, page, pageSize);
    }

    public async Task<PostResponse> CreatePostAsync(Guid userId, Guid boardId, CreatePostRequest request,
        CancellationToken cancellationToken)
    {
        var board = await _db.CourseBoards
            .SingleOrDefaultAsync(item => item.Id == boardId, cancellationToken)
            ?? throw new KeyNotFoundException("板块不存在");
        await EnsureEnrolledAsync(userId, board.CourseOfferingId, cancellationToken);

        var post = new Post
        {
            BoardId = boardId,
            AuthorId = userId,
            Title = request.Title.Trim(),
            Content = request.Content.Trim(),
            Zone = request.Zone,
            TeachingWeek = request.TeachingWeek
        };
        _db.Posts.Add(post);
        await _db.SaveChangesAsync(cancellationToken);

        return await _db.Posts.AsNoTracking()
            .Where(item => item.Id == post.Id)
            .Select(item => new PostResponse(item.Id, item.BoardId, item.Title, item.Content, item.Zone,
                item.TeachingWeek, item.ReplyCount, item.Author.Nickname, item.CreatedAt, 0, false, item.AuthorId, false, 0))
            .SingleAsync(cancellationToken);
    }

    public async Task<PostDetailResponse?> GetPostAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        var post = await _db.Posts.AsNoTracking()
            .Include(item => item.Board)
            .Where(item => item.Id == postId)
            .Select(item => new
            {
                item.Id, item.AuthorId, item.BoardId, item.Title, item.Content, item.Zone, item.TeachingWeek, item.ReplyCount,
                AuthorNickname = item.Author.Nickname, item.CreatedAt,
                item.Board.CourseOfferingId,
                LikeCount = _db.PostLikes.Count(like => like.PostId == item.Id),
                FavoriteCount = _db.PostFavorites.Count(favorite => favorite.PostId == item.Id),
                FavoritedByMe = _db.PostFavorites.Any(favorite => favorite.PostId == item.Id && favorite.UserId == userId),
                LikedByMe = _db.PostLikes.Any(like => like.PostId == item.Id && like.UserId == userId)
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (post is null)
            return null;
        await EnsureEnrolledAsync(userId, post.CourseOfferingId, cancellationToken);

        // BR10 / R11：AI 回答按置信度分级隐藏（<0.7 需 1 次、0.7–0.85 需 2 次、≥0.85 需 3 次负反馈），
        // 人工评论保持原有门槛（<2）。
        var comments = await _db.Comments.AsNoTracking()
            .Where(comment => comment.PostId == postId && !comment.IsHidden &&
                (comment.IsAIAnswer
                    ? (comment.Confidence ?? 0) < GenieCommentFeedbackService.LowConfidenceThreshold
                        ? comment.NegativeCount < 1
                        : comment.Confidence < GenieCommentFeedbackService.HighConfidenceThreshold
                            ? comment.NegativeCount < 2
                            : comment.NegativeCount < 3
                    : comment.NegativeCount < 2))
            .OrderBy(comment => comment.CreatedAt)
            .Select(comment => new
            {
                comment.Id,
                comment.AuthorId,
                FeedbackSubmitted = _db.GenieCommentFeedbacks.Any(feedback => feedback.CommentId == comment.Id && feedback.UserId == userId),
                AuthorNickname = comment.Author != null ? comment.Author.Nickname : null,
                comment.IsAIAnswer,
                comment.IsGenieGuidance,
                comment.Confidence,
                comment.ReviewStatus,
                comment.Content,
                comment.CreatedAt,
                comment.AISources
            })
            .ToListAsync(cancellationToken);

        return new PostDetailResponse(
            new PostResponse(post.Id, post.BoardId, post.Title, post.Content, post.Zone,
                post.TeachingWeek, post.ReplyCount, post.AuthorNickname, post.CreatedAt,
                post.LikeCount, post.LikedByMe, post.AuthorId, post.FavoritedByMe, post.FavoriteCount),
            comments.Select(comment => new CommentResponse(comment.Id, comment.AuthorNickname,
                comment.IsAIAnswer, comment.Confidence, comment.ReviewStatus, comment.Content,
                comment.CreatedAt, comment.IsGenieGuidance,
                ReadCitations(comment.AISources), comment.AuthorId, comment.FeedbackSubmitted)).ToList());
    }

    public async Task<CommentResponse> CreateCommentAsync(Guid userId, Guid postId, CreateCommentRequest request,
        CancellationToken cancellationToken)
    {
        var post = await _db.Posts.AsNoTracking().Include(item => item.Board)
            .SingleOrDefaultAsync(item => item.Id == postId, cancellationToken)
            ?? throw new KeyNotFoundException("帖子不存在");
        await EnsureEnrolledAsync(userId, post.Board.CourseOfferingId, cancellationToken);

        var comment = new Comment
        {
            PostId = postId,
            AuthorId = userId,
            Content = request.Content.Trim()
        };
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await _db.Posts.Where(item => item.Id == postId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.ReplyCount, item => item.ReplyCount + 1)
                .SetProperty(item => item.HasHumanReply, true), cancellationToken);
        if (updated == 0)
            throw new KeyNotFoundException("帖子不存在");
        _db.Comments.Add(comment);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new CommentResponse(comment.Id, (await _db.Users.AsNoTracking()
                .Where(user => user.Id == userId).Select(user => user.Nickname)
                .SingleAsync(cancellationToken)),
            false, null, ReviewStatus.None, comment.Content, comment.CreatedAt, AuthorId: userId);
    }

    public async Task<bool> DeletePostAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        var post = await _db.Posts.SingleOrDefaultAsync(item => item.Id == postId, cancellationToken);
        if (post is null || post.AuthorId != userId)
            return false;

        _db.Posts.Remove(post); // 评论随级联删除
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<PostsPageResponse?> SearchPostsAsync(Guid userId, Guid boardId, string? search, int page,
        int pageSize, CancellationToken cancellationToken, PostZone? zone = null)
    {
        var board = await _db.CourseBoards.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == boardId, cancellationToken);
        if (board is null)
            return null;
        // BR6：仅可见本人所在课程板块
        await EnsureEnrolledAsync(userId, board.CourseOfferingId, cancellationToken);

        var keyword = search?.Trim();
        var query = _db.Posts.AsNoTracking()
            .Where(post => post.BoardId == boardId && (zone == null || post.Zone == zone));
        if (!string.IsNullOrEmpty(keyword))
            query = query.Where(post => post.Title.Contains(keyword) || post.Content.Contains(keyword));

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(post => post.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(post => new PostResponse(post.Id, post.BoardId, post.Title, post.Content, post.Zone,
                post.TeachingWeek, post.ReplyCount, post.Author.Nickname, post.CreatedAt,
                _db.PostLikes.Count(like => like.PostId == post.Id),
                _db.PostLikes.Any(like => like.PostId == post.Id && like.UserId == userId), post.AuthorId,
                _db.PostFavorites.Any(favorite => favorite.PostId == post.Id && favorite.UserId == userId),
                _db.PostFavorites.Count(favorite => favorite.PostId == post.Id)))
            .ToListAsync(cancellationToken);

        return new PostsPageResponse(items, total, page, pageSize);
    }

    public async Task<IReadOnlyList<BoardSummaryResponse>> GetMyBoardsAsync(Guid userId,
        CancellationToken cancellationToken)
    {
        return await _db.Enrollments.AsNoTracking()
            .Include(enrollment => enrollment.CourseOffering)
            .ThenInclude(course => course.CourseBoard)
            .Where(enrollment => enrollment.UserId == userId
                && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active
                && enrollment.CourseOffering.CourseBoard != null)
            .Select(enrollment => new BoardSummaryResponse(
                enrollment.CourseOffering.CourseBoard!.Id,
                enrollment.CourseOffering.CourseBoard.Name,
                enrollment.CourseOffering.Id,
                enrollment.CourseOffering.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<LikeResponse> ToggleLikeAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        var post = await _db.Posts.AsNoTracking()
            .Include(item => item.Board)
            .SingleOrDefaultAsync(item => item.Id == postId, cancellationToken)
            ?? throw new KeyNotFoundException("帖子不存在");
        await EnsureEnrolledAsync(userId, post.Board.CourseOfferingId, cancellationToken);

        var existing = await _db.PostLikes.SingleOrDefaultAsync(
            like => like.UserId == userId && like.PostId == postId, cancellationToken);
        bool liked;
        if (existing is not null)
        {
            _db.PostLikes.Remove(existing);
            liked = false;
        }
        else
        {
            _db.PostLikes.Add(new PostLike { UserId = userId, PostId = postId });
            liked = true;
        }
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 并发切换同一条点赞时（双击 / 多端），后到的写入会撞 (UserId, PostId) 主键或删除 0 行。
            // 此时另一次切换已经生效，丢弃本次未提交的变更并回读真实状态，保持响应契约不变。
            _db.ChangeTracker.Clear();
            var actualLiked = await _db.PostLikes.AsNoTracking()
                .AnyAsync(like => like.UserId == userId && like.PostId == postId, cancellationToken);
            var actualCount = await _db.PostLikes.CountAsync(like => like.PostId == postId, cancellationToken);
            return new LikeResponse(actualLiked, actualCount);
        }

        var count = await _db.PostLikes.CountAsync(like => like.PostId == postId, cancellationToken);
        return new LikeResponse(liked, count);
    }

    public async Task<DeleteCommentResult> DeleteCommentAsync(Guid userId, Guid commentId,
        CancellationToken cancellationToken)
    {
        var comment = await _db.Comments.SingleOrDefaultAsync(item => item.Id == commentId, cancellationToken);
        if (comment is null)
            return DeleteCommentResult.NotFound;

        // 本期无角色体系：仅评论作者可删；AI 回答 AuthorId 为 null，任何人都不能物理删除（走负反馈隐藏）。
        if (comment.AuthorId != userId)
            return DeleteCommentResult.Forbidden;

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        _db.Comments.Remove(comment);
        // 回复数 -1（与 CreateComment 的 +1 对称），不低于 0
        await _db.Posts.Where(item => item.Id == comment.PostId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.ReplyCount,
                item => item.ReplyCount > 0 ? item.ReplyCount - 1 : 0), cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return DeleteCommentResult.Deleted;
    }

    private async Task EnsureEnrolledAsync(Guid userId, Guid courseOfferingId, CancellationToken cancellationToken)
    {
        var enrolled = await _db.Enrollments.AnyAsync(enrollment => enrollment.UserId == userId
            && enrollment.CourseOfferingId == courseOfferingId
            && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active, cancellationToken);
        if (!enrolled)
            throw new UnauthorizedAccessException("请先加入该课程");
    }

    private static IReadOnlyList<GeniePostCitation>? ReadCitations(string? sources)
    {
        if (string.IsNullOrWhiteSpace(sources))
            return null;
        try
        {
            return JsonSerializer.Deserialize<GeniePostCitation[]>(sources, CitationJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
