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
    Task<PostsPageResponse> FeedAsync(Guid userId, string? search, Guid? courseId, PostZone? zone,
        bool recommended, int page, int pageSize, CancellationToken ct, string? mode = null);
    Task<PostResponse> PublishAsync(Guid userId, CreatePostRequest request, CancellationToken ct);
    Task<List<CourseTagResponse>> TagsAsync(string? search, CancellationToken ct);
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

    private readonly AiReplyPlanner? _planner;
    public BoardService(GenieDbContext db, AiReplyPlanner? planner = null) => (_db, _planner) = (db, planner);

    public Task<List<CourseTagResponse>> TagsAsync(string? search, CancellationToken ct)
    {
        var keyword = search?.Trim() ?? "";
        return _db.CourseOfferings.AsNoTracking()
            .Where(c => c.Status == CourseStatus.Confirmed && c.Code != null &&
                (c.Name.Contains(keyword) || c.Code.Contains(keyword)))
            .OrderBy(c => c.Name).ThenBy(c => c.Code)
            .Select(c => new CourseTagResponse(c.Id, c.Name, c.Code!)).ToListAsync(ct);
    }

    public async Task<PostsPageResponse> FeedAsync(Guid userId, string? search, Guid? courseId,
        PostZone? zone, bool recommended, int page, int pageSize, CancellationToken ct, string? mode = null)
    {
        var posts = _db.Posts.AsNoTracking().Where(p => p.BoardId == null);
        var now = DateTime.Now;
        var day = now.AddDays(-1);
        var three = now.AddDays(-3);
        var week = now.AddDays(-7);
        var month = now.AddDays(-30);
        if (mode == "mine") posts = posts.Where(p => p.AuthorId == userId);
        if (mode == "featured") posts = posts.Where(p => p.Highlight != null && p.Highlight.IsFeatured);
        if (mode == "hot") posts = posts.Where(p => p.CreatedAt >= week);
        if (zone.HasValue) posts = posts.Where(p => p.Zone == zone);
        if (courseId.HasValue) posts = posts.Where(p => p.Tags.Any(t => t.CourseOfferingId == courseId));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var key = search.Trim();
            posts = posts.Where(p => p.Title.Contains(key) || p.Content.Contains(key) ||
                p.Tags.Any(t => t.CourseOffering.Name.Contains(key) || t.CourseOffering.Code!.Contains(key)));
        }
        var count = await posts.CountAsync(ct);
        var mine = _db.Enrollments.Where(e => e.UserId == userId && e.IsConfirmed &&
            e.Status == EnrollmentStatus.Active).Select(e => e.CourseOfferingId);
        var follows = _db.CourseFollows.Where(f => f.UserId == userId).Select(f => f.CourseOfferingId);
        var candidates = posts.Select(p => new
        {
            Post = p,
            Pin = p.Highlight != null && p.Highlight.IsPinned,
            Freshness = p.CreatedAt >= day ? 30 : p.CreatedAt >= three ? 24 :
                p.CreatedAt >= week ? 18 : p.CreatedAt >= month ? 9 : 0,
            Heat = _db.VisibleReplies.Count(c => c.PostId == p.Id) * 3 + p.Likes.Count + 2 * _db.PostFavorites.Count(f => f.PostId == p.Id),
            Enrolled = p.Tags.Any(t => mine.Contains(t.CourseOfferingId)),
            Followed = p.Tags.Any(t => follows.Contains(t.CourseOfferingId))
        });
        var sorted = mode == "hot"
            ? candidates.OrderByDescending(x => x.Heat * x.Freshness)
            : candidates.OrderByDescending(x => x.Pin)
                .ThenByDescending(x => recommended
                    ? (x.Enrolled ? 40 : 0) + x.Freshness + (x.Heat > 20 ? 20 : x.Heat) + (x.Followed ? 10 : 0)
                    : 0);
        var ordered = sorted.ThenByDescending(x => x.Post.CreatedAt).ThenByDescending(x => x.Post.Id);
        var items = await Project(ordered.Select(x => x.Post)
            .Skip((page - 1) * pageSize).Take(pageSize), userId).ToListAsync(ct);
        return new PostsPageResponse(items, count, page, pageSize);
    }

    private IQueryable<PostResponse> Project(IQueryable<Post> posts, Guid userId) =>
        posts.Select(p => new PostResponse(p.Id, p.BoardId, p.Title, p.Content, p.Zone,
            p.TeachingWeek, _db.VisibleReplies.Count(c => c.PostId == p.Id), p.Author.Nickname, p.CreatedAt,
            p.Likes.Count, p.Likes.Any(l => l.UserId == userId), p.AuthorId,
            _db.PostFavorites.Any(f => f.PostId == p.Id && f.UserId == userId),
            _db.PostFavorites.Count(f => f.PostId == p.Id),
            p.Tags.OrderBy(t => t.CourseOffering.Name)
                .Select(t => new CourseTagResponse(t.CourseOfferingId, t.CourseOffering.Name, t.CourseOffering.Code!)).ToList())
        {
            AiReplyEnabled = p.AiReplyEnabled,
            AiReplyDelayMinutes = p.AiReplyDelayMinutes,
            AiReplyDueAt = p.AiReplyDueAt,
            AiReplyState = p.AiReplyState,
            AiReplySkipReason = p.AuthorId == userId ? p.AiReplySkipReason : null,
            IsPinned = p.Highlight != null && p.Highlight.IsPinned,
            IsFeatured = p.Highlight != null && p.Highlight.IsFeatured
        });

    public async Task<PostResponse> PublishAsync(Guid userId, CreatePostRequest request, CancellationToken ct)
    {
        await EnsureCanSpeakAsync(userId, ct);
        var ids = request.CourseIds;
        if (ids.Length > 3 || ids.Distinct().Count() != ids.Length || !Enum.IsDefined(request.Zone) ||
            (ids.Length > 0 && await _db.CourseOfferings.CountAsync(c => ids.Contains(c.Id) &&
                c.Status == CourseStatus.Confirmed && c.Code != null, ct) != ids.Length))
            throw new global::Genie.Api.Common.DomainException("请选择有效分区，课程标签最多三个且不能重复");
        var post = new Post
        {
            AuthorId = userId, Title = request.Title.Trim(), Content = request.Content.Trim(),
            AiReplyEnabled = request.AiReplyEnabled, AiReplyDelayMinutes = request.AiReplyDelayMinutes,
            Zone = request.Zone, TeachingWeek = request.TeachingWeek,
            Tags = ids.Select(id => new PostCourseTag { CourseOfferingId = id }).ToList()
        };
        _db.Posts.Add(post);
        await SavePostAsync(post, ct);
        return await Project(_db.Posts.Where(p => p.Id == post.Id), userId).SingleAsync(ct);
    }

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

        var items = await Project(query.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize), userId).ToListAsync(cancellationToken);

        return new PostsPageResponse(items, total, page, pageSize);
    }

    public async Task<PostResponse> CreatePostAsync(Guid userId, Guid boardId, CreatePostRequest request,
        CancellationToken cancellationToken)
    {
        await EnsureCanSpeakAsync(userId, cancellationToken);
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
            AiReplyEnabled = request.AiReplyEnabled, AiReplyDelayMinutes = request.AiReplyDelayMinutes,
            Zone = request.Zone,
            TeachingWeek = request.TeachingWeek
        };
        _db.Posts.Add(post);
        await SavePostAsync(post, cancellationToken);
        return await Project(_db.Posts.Where(p => p.Id == post.Id), userId).SingleAsync(cancellationToken);
    }

    private async Task SavePostAsync(Post post, CancellationToken ct)
    {
        if (_planner == null) await _db.SaveChangesAsync(ct);
        else await _planner.SaveAsync(await _db.Users.SingleAsync(u => u.Id == post.AuthorId, ct), [post], ct);
    }

    public async Task<PostDetailResponse?> GetPostAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        var post = await Project(_db.Posts.AsNoTracking().Where(p => p.Id == postId), userId)
            .SingleOrDefaultAsync(cancellationToken);
        if (post == null) return null;
        if (post.BoardId is Guid boardId)
        {
            var courseId = await _db.CourseBoards.Where(b => b.Id == boardId)
                .Select(b => b.CourseOfferingId).SingleAsync(cancellationToken);
            await EnsureEnrolledAsync(userId, courseId, cancellationToken);
        }

        // BR10 / R11：AI 回答按置信度分级隐藏（<0.7 需 1 次、0.7–0.85 需 2 次、≥0.85 需 3 次负反馈），
        // 人工评论保持原有门槛（<2）。
        var visible = _planner is { Enabled: false } ? _db.VisibleReplies : _db.Comments;
        var comments = await visible.AsNoTracking()
            .Where(comment => comment.PostId == postId && !comment.IsHidden &&
                ((comment.IsAIAnswer && comment.ReviewStatus == ReviewStatus.Passed) || (comment.IsAIAnswer
                    ? (comment.Confidence ?? 0) < GenieCommentFeedbackService.LowConfidenceThreshold
                        ? comment.NegativeCount < 1
                        : comment.Confidence < GenieCommentFeedbackService.HighConfidenceThreshold
                            ? comment.NegativeCount < 2
                            : comment.NegativeCount < 3
                    : comment.NegativeCount < 2)))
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
                Content = comment.IsDeleted ? "该评论已删除" : comment.Content,
                comment.CreatedAt,
                comment.AISources, comment.AuthorType, comment.AiModelName,
                comment.ParentId,
                comment.ReplyToCommentId,
                comment.IsDeleted,
                ReplyToNickname = comment.ReplyToCommentId == null ? null
                    : _db.Comments.Where(parent => parent.Id == comment.ReplyToCommentId)
                        .Select(parent => parent.Author!.Nickname).FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        return new PostDetailResponse(
            post,
            comments.Select(comment => new CommentResponse(comment.Id, comment.AuthorNickname,
                comment.IsAIAnswer, comment.Confidence, comment.ReviewStatus, comment.Content,
                comment.CreatedAt, comment.IsGenieGuidance,
                ReadCitations(comment.AISources), comment.AuthorId, comment.FeedbackSubmitted,
                comment.AuthorType, comment.AiModelName,
                comment.ParentId, comment.ReplyToCommentId, comment.ReplyToNickname, comment.IsDeleted)).ToList());
    }

    public async Task<CommentResponse> CreateCommentAsync(Guid userId, Guid postId, CreateCommentRequest request,
        CancellationToken cancellationToken)
    {
        await EnsureCanSpeakAsync(userId, cancellationToken);
        var post = await _db.Posts.AsNoTracking().Include(item => item.Board)
            .SingleOrDefaultAsync(item => item.Id == postId, cancellationToken)
            ?? throw new KeyNotFoundException("帖子不存在");
        if (post.Board != null) await EnsureEnrolledAsync(userId, post.Board.CourseOfferingId, cancellationToken);

        var parent = request.ParentCommentId is Guid parentId
            ? await _db.Comments.AsNoTracking()
                .Where(item => item.Id == parentId)
                .Select(item => new { item.Id, item.PostId, item.ParentId })
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        if (request.ParentCommentId is not null && (parent is null || parent.PostId != postId))
            throw new global::Genie.Api.Common.DomainException("父评论不存在或不属于当前帖子");
        // 楼中楼只保留两层：回复一条回复时仍挂到根评论下，并记录具体回复对象。
        var rootId = parent is null ? (Guid?)null : parent.ParentId ?? parent.Id;
        var replyToId = parent?.Id;

        var comment = new Comment
        {
            PostId = postId,
            AuthorId = userId,
            ParentId = rootId,
            ReplyToCommentId = replyToId,
            Content = request.Content.Trim()
        };
        var completedPlan = Guid.NewGuid();
        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        var updated = await _db.Posts.Where(item => item.Id == postId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.ReplyCount, item => item.ReplyCount + 1)
                .SetProperty(item => item.AiPlanId, completedPlan)
                .SetProperty(item => item.AiReplyState, p => p.AiReplyState == AiReplyState.Answered
                    ? AiReplyState.Answered : AiReplyState.Skipped)
                .SetProperty(item => item.AiReplyDueAt, (DateTime?)null)
                .SetProperty(item => item.AiJobId, (string?)null)
                .SetProperty(item => item.HasHumanReply, true), cancellationToken);
        if (updated == 0)
            throw new KeyNotFoundException("帖子不存在");
        _db.Comments.Add(comment);
        if (post.BoardId == null && post.AuthorId != userId)
            _db.ForumActivities.Add(new ForumActivity { ActorId = userId, PostId = postId, Comment = comment });
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        _planner?.Cancel(post.AiJobId);
        // ExecuteUpdate 绕过跟踪器，同一作用域后续写入须使用新版本。
        if (_db.Posts.Local.FirstOrDefault(p => p.Id == postId) is Post tracked)
            await _db.Entry(tracked).ReloadAsync(cancellationToken);
        return new CommentResponse(comment.Id, (await _db.Users.AsNoTracking()
                .Where(user => user.Id == userId).Select(user => user.Nickname)
                .SingleAsync(cancellationToken)),
            false, null, ReviewStatus.None, comment.Content, comment.CreatedAt, AuthorId: userId,
            ParentCommentId: rootId, ReplyToCommentId: replyToId,
            ReplyToNickname: replyToId is Guid replyTo
                ? await _db.Comments.AsNoTracking().Where(item => item.Id == replyTo)
                    .Select(item => item.Author!.Nickname).SingleOrDefaultAsync(cancellationToken)
                : null);
    }

    public async Task<bool> DeletePostAsync(Guid userId, Guid postId, CancellationToken cancellationToken)
    {
        var post = await _db.Posts.SingleOrDefaultAsync(item => item.Id == postId, cancellationToken);
        if (post is null || post.AuthorId != userId)
            return false;

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        await ModerationService.CloseReportsAsync(_db, postId, null, userId, ReportState.Withdrawn, "作者删除原帖", cancellationToken);
        _db.Posts.Remove(post); // 评论随级联删除
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        _planner?.Cancel(post.AiJobId);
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
        var items = await Project(query.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize), userId).ToListAsync(cancellationToken);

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
        if (post.Board != null) await EnsureEnrolledAsync(userId, post.Board.CourseOfferingId, cancellationToken);

        var existing = await _db.PostLikes.SingleOrDefaultAsync(
            like => like.UserId == userId && like.PostId == postId, cancellationToken);
        bool liked;
        if (existing is not null)
        {
            _db.PostLikes.Remove(existing);
            if (post.BoardId == null && post.AuthorId != userId)
                _db.ForumActivities.RemoveRange(await _db.ForumActivities.Where(a =>
                    a.PostId == postId && a.ActorId == userId && a.CommentId == null).ToListAsync(cancellationToken));
            liked = false;
        }
        else
        {
            _db.PostLikes.Add(new PostLike { UserId = userId, PostId = postId });
            if (post.BoardId == null && post.AuthorId != userId)
                _db.ForumActivities.Add(new ForumActivity { ActorId = userId, PostId = postId });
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

        // 作者自删与管理员处置分开，管理操作必须留痕。
        if (comment.AuthorId != userId)
            return DeleteCommentResult.Forbidden;
        if (comment.IsDeleted)
            return DeleteCommentResult.Deleted;

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        await ModerationService.CloseReportsAsync(_db, comment.PostId, commentId, userId, ReportState.Withdrawn, "作者删除评论", cancellationToken);
        // 软删：保留记录以承载子回复，接口对父评论返回 isDeleted 占位。
        comment.IsDeleted = true;
        await _db.ForumActivities.Where(activity => activity.CommentId == commentId)
            .ExecuteDeleteAsync(cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return DeleteCommentResult.Deleted;
    }

    private async Task EnsureCanSpeakAsync(Guid userId, CancellationToken ct)
    {
        if (await _db.Users.AnyAsync(u => u.Id == userId && u.IsMuted, ct))
            throw new global::Genie.Api.Common.DomainException("账号已被禁言，暂时无法发帖或评论", 403);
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
