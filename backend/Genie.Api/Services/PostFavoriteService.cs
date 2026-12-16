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
        var courseId = await db.Posts.Where(post => post.Id == postId)
            .Select(post => (Guid?)post.Board.CourseOfferingId).SingleOrDefaultAsync(ct);
        if (courseId is null) return false;
        if (!await db.Enrollments.AnyAsync(item => item.UserId == userId
                && item.CourseOfferingId == courseId && item.IsConfirmed && item.Status == EnrollmentStatus.Active, ct))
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
            && db.Enrollments.Any(enrollment => enrollment.UserId == userId
                && enrollment.CourseOfferingId == item.Post.Board.CourseOfferingId
                && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.PostId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new PostResponse(item.Post.Id, item.Post.BoardId, item.Post.Title, item.Post.Content,
                item.Post.Zone, item.Post.TeachingWeek, item.Post.ReplyCount, item.Post.Author.Nickname,
                item.Post.CreatedAt, db.PostLikes.Count(like => like.PostId == item.PostId),
                db.PostLikes.Any(like => like.PostId == item.PostId && like.UserId == userId),
                item.Post.AuthorId, true, db.PostFavorites.Count(favorite => favorite.PostId == item.PostId))).ToListAsync(ct);
        return new PostsPageResponse(items, total, page, pageSize);
    }
}
