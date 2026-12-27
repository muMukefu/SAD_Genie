using Genie.Api.Data;
using Genie.Api.DTOs.Community;
using Genie.Api.Enums;
using Genie.Api.Extensions;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/community")]
public sealed class CommunityController(GenieDbContext db) : ControllerBase
{
    [HttpGet("search")]
    public async Task<ActionResult<CommunitySearchResponse>> Search(
        [FromServices] CommunitySearchService search,
        CancellationToken ct, [FromQuery] string? q, [FromQuery] string? courseTag = null,
        [FromQuery] string? zone = null, [FromQuery] int limit = 20)
    {
        var query = q?.Trim();
        if (string.IsNullOrEmpty(query) || query.EnumerateRunes().Count() > 50)
            return BadRequest("q 去除首尾空白后须为 1–50 字");
        if (limit is < 1 or > 30) return BadRequest("limit 须为 1–30");
        if (zone is not (null or "QnA" or "Casual")) return BadRequest("zone 须为 QnA 或 Casual");
        if (courseTag?.Trim().Length > 100) return BadRequest("courseTag 须不超过 100 字");

        return Ok(await search.SearchAsync(User.GetUserId(), query, courseTag?.Trim(),
            zone == null ? null : Enum.Parse<PostZone>(zone), limit, ct));
    }

    private IQueryable<ForumActivity> Inbox(Guid userId) => db.ForumActivities
        .Where(a => a.Post.BoardId == null &&
            (a.RecipientId == userId || (a.RecipientId == null && a.Post.AuthorId == userId)) &&
            (a.CommentId == null || db.ActiveComments.Any(c => c.Id == a.CommentId)));

    [HttpGet]
    public async Task<IActionResult> Summary(CancellationToken ct)
    {
        var userId = User.GetUserId();
        var week = DateTime.Now.AddDays(-7);
        var followed = await db.CourseFollows.Where(f => f.UserId == userId)
            .Select(f => f.CourseOfferingId).ToListAsync(ct);
        var hot = await db.Set<PostCourseTag>().Where(t => t.Post.BoardId == null &&
                t.Post.CreatedAt >= week && t.CourseOffering.Status == CourseStatus.Confirmed &&
                t.CourseOffering.Code != null)
            .GroupBy(t => t.CourseOfferingId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .OrderByDescending(t => t.Count).ThenBy(t => t.Id).Take(6).ToListAsync(ct);
        var unread = await Inbox(userId).CountAsync(a => a.ReadAt == null, ct);
        return Ok(new { followed, hot, unread });
    }

    [HttpPut("follows/{courseId:guid}")]
    public async Task<IActionResult> Follow(Guid courseId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (!await db.CourseOfferings.AnyAsync(c => c.Id == courseId &&
                c.Status == CourseStatus.Confirmed && c.Code != null, ct))
            return NotFound();
        if (!await db.CourseFollows.AnyAsync(f => f.UserId == userId && f.CourseOfferingId == courseId, ct))
        {
            db.CourseFollows.Add(new CourseFollow { UserId = userId, CourseOfferingId = courseId });
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                if (!await db.CourseFollows.AnyAsync(f => f.UserId == userId && f.CourseOfferingId == courseId, ct))
                    throw;
            }
        }
        return NoContent();
    }

    [HttpDelete("follows/{courseId:guid}")]
    public async Task<IActionResult> Unfollow(Guid courseId, CancellationToken ct)
    {
        var userId = User.GetUserId();
        await db.CourseFollows.Where(f => f.UserId == userId && f.CourseOfferingId == courseId)
            .ExecuteDeleteAsync(ct);
        return NoContent();
    }

    [HttpGet("comments")]
    public async Task<IActionResult> Comments(CancellationToken ct, [FromQuery] int page = 1)
    {
        var userId = User.GetUserId();
        var query = db.ActiveComments.Where(c => c.AuthorId == userId && c.Post.BoardId == null);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Skip((Math.Clamp(page, 1, 10000) - 1) * 10).Take(10)
            .Select(c => new { c.Id, c.PostId, c.Post.Title, c.Content, c.CreatedAt }).ToListAsync(ct);
        return Ok(new { total, items });
    }

    [HttpGet("messages")]
    public async Task<IActionResult> Messages(CancellationToken ct, [FromQuery] int page = 1)
    {
        var query = Inbox(User.GetUserId());
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Skip((Math.Clamp(page, 1, 10000) - 1) * 10).Take(10)
            .Select(a => new { a.Id, a.PostId, a.CommentId, a.Post.Title, CreatedAt = DateTime.SpecifyKind(a.CreatedAt, DateTimeKind.Utc), a.ReadAt,
                a.Actor.Nickname, Content = a.Comment == null ? null : a.Comment.Content }).ToListAsync(ct);
        return Ok(new { total, items });
    }

    [HttpPut("messages/read")]
    public async Task<IActionResult> Read(CancellationToken ct, [FromQuery] Guid? id = null)
    {
        var query = Inbox(User.GetUserId()).Where(a => a.ReadAt == null);
        if (id.HasValue) query = query.Where(a => a.Id == id);
        var now = DateTime.UtcNow;
        var ids = query.Select(a => a.Id);
        await db.ForumActivities.Where(a => ids.Contains(a.Id)).ExecuteUpdateAsync(s => s.SetProperty(a => a.ReadAt, now), ct);
        return NoContent();
    }

    public record HighlightRequest(bool IsPinned, bool IsFeatured);

    [HttpPut("highlights/{postId:guid}")]
    public async Task<IActionResult> Highlight(Guid postId, HighlightRequest request, CancellationToken ct)
    {
        var userId = User.GetUserId();
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.Role == UserRole.Admin, ct))
            return Forbid();
        var flagsTitle = await db.Posts.Where(p => p.Id == postId && p.BoardId == null).Select(p => p.Title).SingleOrDefaultAsync(ct);
        if (flagsTitle == null) return NotFound();
        var flags = await db.PostHighlights.FindAsync([postId], ct);
        if (flags == null)
        {
            flags = new PostHighlight { PostId = postId };
            db.PostHighlights.Add(flags);
        }
        if (flags.IsPinned != request.IsPinned)
            ModerationService.Log(db, userId, request.IsPinned ? "置顶" : "取消置顶", postId, flagsTitle);
        if (flags.IsFeatured != request.IsFeatured)
            ModerationService.Log(db, userId, request.IsFeatured ? "设为精华" : "取消精华", postId, flagsTitle);
        flags.IsPinned = request.IsPinned;
        flags.IsFeatured = request.IsFeatured;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }
}
