using Genie.Api.Data;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public sealed class PostFavoriteService(GenieDbContext db)
{
    public async Task<bool> SetAsync(Guid userId, Guid postId, bool favorited, CancellationToken ct)
    {
        var post = await db.Posts.AsNoTracking().Include(p => p.Board).SingleOrDefaultAsync(p => p.Id == postId, ct);
        if (post == null) return false;
        if (post.Board is { } board && !await db.Enrollments.AnyAsync(item => item.UserId == userId
                && item.CourseOfferingId == board.CourseOfferingId && item.IsConfirmed && item.Status == EnrollmentStatus.Active, ct))
            throw new UnauthorizedAccessException("请先加入该课程");

        if (!favorited)
        {
            await db.PostFavorites.Where(item => item.UserId == userId && item.PostId == postId).ExecuteDeleteAsync(ct);
            return true;
        }
        if (await db.PostFavorites.AnyAsync(item => item.UserId == userId && item.PostId == postId, ct))
            return true;
        var favorite = new PostFavorite { UserId = userId, PostId = postId };
        db.PostFavorites.Add(favorite);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.Entry(favorite).State = EntityState.Detached;
            if (!await db.PostFavorites.AnyAsync(item => item.UserId == userId && item.PostId == postId, ct)) throw;
        }
        return true;
    }

    public async Task<FavoriteResponse> GetStateAsync(Guid userId, Guid postId, CancellationToken ct) => new(
        await db.PostFavorites.AnyAsync(item => item.UserId == userId && item.PostId == postId, ct),
        await db.PostFavorites.CountAsync(item => item.PostId == postId, ct));

    public async Task<PostsPageResponse> ListAsync(Guid userId, int page, int pageSize, CancellationToken ct)
    {
        var query = db.PostFavorites.AsNoTracking().Where(item => item.UserId == userId
            && (item.Post.BoardId == null || db.Enrollments.Any(enrollment => enrollment.UserId == userId
                && enrollment.CourseOfferingId == item.Post.Board!.CourseOfferingId
                && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active)));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.PostId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new PostResponse(item.Post.Id, item.Post.BoardId, item.Post.Title, item.Post.Content,
                item.Post.Zone, item.Post.TeachingWeek,
                db.VisibleReplies.Count(c => c.PostId == item.PostId), item.Post.Author.Nickname,
                item.Post.CreatedAt, db.PostLikes.Count(like => like.PostId == item.PostId),
                db.PostLikes.Any(like => like.PostId == item.PostId && like.UserId == userId),
                item.Post.AuthorId, true, db.PostFavorites.Count(favorite => favorite.PostId == item.PostId),
                item.Post.Tags.Select(t => new CourseTagResponse(t.CourseOfferingId, t.CourseOffering.Name, t.CourseOffering.Code!)).ToList())
            {
                AiReplyEnabled = item.Post.AiReplyEnabled,
                AiReplyDelayMinutes = item.Post.AiReplyDelayMinutes,
                AiReplyDueAt = item.Post.AiReplyDueAt,
                AiReplyState = item.Post.AiReplyState,
                AiReplySkipReason = item.Post.AuthorId == userId ? item.Post.AiReplySkipReason : null,
                IsPinned = item.Post.Highlight != null && item.Post.Highlight.IsPinned,
                IsFeatured = item.Post.Highlight != null && item.Post.Highlight.IsFeatured
            }).ToListAsync(ct);
        return new PostsPageResponse(items, total, page, pageSize);
    }

    public async Task<PostsPageResponse> ListLikedAsync(Guid userId, int page, int pageSize, CancellationToken ct)
    {
        var query = db.PostLikes.AsNoTracking().Where(item => item.UserId == userId
            && (item.Post.BoardId == null || db.Enrollments.Any(enrollment => enrollment.UserId == userId
                && enrollment.CourseOfferingId == item.Post.Board!.CourseOfferingId
                && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active)));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(item => item.Post.CreatedAt).ThenBy(item => item.PostId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new PostResponse(item.Post.Id, item.Post.BoardId, item.Post.Title, item.Post.Content,
                item.Post.Zone, item.Post.TeachingWeek,
                db.VisibleReplies.Count(c => c.PostId == item.PostId), item.Post.Author.Nickname,
                item.Post.CreatedAt, db.PostLikes.Count(like => like.PostId == item.PostId), true,
                item.Post.AuthorId, db.PostFavorites.Any(favorite => favorite.PostId == item.PostId && favorite.UserId == userId),
                db.PostFavorites.Count(favorite => favorite.PostId == item.PostId),
                item.Post.Tags.Select(t => new CourseTagResponse(t.CourseOfferingId, t.CourseOffering.Name, t.CourseOffering.Code!)).ToList())
            {
                AiReplyEnabled = item.Post.AiReplyEnabled,
                AiReplyDelayMinutes = item.Post.AiReplyDelayMinutes,
                AiReplyDueAt = item.Post.AiReplyDueAt,
                AiReplyState = item.Post.AiReplyState,
                AiReplySkipReason = item.Post.AuthorId == userId ? item.Post.AiReplySkipReason : null,
                IsPinned = item.Post.Highlight != null && item.Post.Highlight.IsPinned,
                IsFeatured = item.Post.Highlight != null && item.Post.Highlight.IsFeatured
            }).ToListAsync(ct);
        return new PostsPageResponse(items, total, page, pageSize);
    }
}
