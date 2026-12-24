using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Extensions;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Controllers;

[Authorize, ApiController, Route("api/admin")]
public sealed class ManagementController(GenieDbContext db, ModerationService moderation) : ControllerBase
{
    public record ReportRequest(Guid PostId, Guid? CommentId, string Reason);
    public record Decision(string Reason);

    [HttpPost("/api/reports")]
    public async Task<IActionResult> Report(ReportRequest request, CancellationToken ct)
    {
        await moderation.ReportAsync(User.GetUserId(), request.PostId, request.CommentId, request.Reason, ct);
        return NoContent();
    }

    private async Task<IActionResult> PageAsync<T>(IQueryable<T> rows, int page, CancellationToken ct)
    {
        const int pageSize = 12;
        var total = await rows.CountAsync(ct);
        page = Math.Clamp(page, 1, Math.Max(1, (total + pageSize - 1) / pageSize));
        var items = await rows.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return Ok(new { total, page, pageSize, items });
    }

    [HttpGet("overview")]
    public async Task<IActionResult> Overview(CancellationToken ct)
    {
        await ModerationService.RequireAdminAsync(db, User.GetUserId(), ct);
        var today = DateTime.Now.Date;
        var start = today.AddDays(-6);
        var posts = db.Posts.Where(p => p.BoardId == null);
        var comments = db.Comments.Where(c => c.Post.BoardId == null && c.AuthorId != null && !c.IsHidden);
        var dailyPosts = await posts.Where(p => p.CreatedAt >= start).GroupBy(p => p.CreatedAt.Date)
            .Select(g => new { Date = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Date, x => x.Count, ct);
        var dailyComments = await comments.Where(c => c.CreatedAt >= start).GroupBy(c => c.CreatedAt.Date)
            .Select(g => new { Date = g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Date, x => x.Count, ct);
        var trend = Enumerable.Range(0, 7).Select(i => start.AddDays(i)).Select(date => new
        {
            date = date.ToString("MM/dd"), posts = dailyPosts.GetValueOrDefault(date),
            comments = dailyComments.GetValueOrDefault(date)
        });
        return Ok(new
        {
            users = await db.Users.CountAsync(ct),
            muted = await db.Users.CountAsync(u => u.IsMuted, ct),
            posts = await posts.CountAsync(ct), comments = await comments.CountAsync(ct),
            pending = await db.ForumReports.CountAsync(r => r.State == ReportState.Pending, ct),
            reviews = await db.Comments.CountAsync(c => c.IsAIAnswer && !c.IsGenieGuidance && c.ReviewStatus == ReviewStatus.Pending, ct),
            trend
        });
    }

    [HttpGet("users")]
    public async Task<IActionResult> Users(string? search, CancellationToken ct, int page = 1)
    {
        await ModerationService.RequireAdminAsync(db, User.GetUserId(), ct);
        var rows = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
            rows = rows.Where(u => u.Nickname.Contains(search) || u.Email.Contains(search));
        return await PageAsync(rows.OrderByDescending(u => u.IsMuted).ThenBy(u => u.Email)
            .Select(u => new { u.Id, u.Nickname, u.Email, u.Role, u.IsMuted, u.MuteReason, u.CreatedAt,
                postCount = u.Posts.Count(p => p.BoardId == null) }), page, ct);
    }

    [HttpGet("reports")]
    public async Task<IActionResult> Reports(CancellationToken ct, bool closed = false, int page = 1)
    {
        await ModerationService.RequireAdminAsync(db, User.GetUserId(), ct);
        var rows = db.ForumReports.Where(r => (r.State != ReportState.Pending) == closed);
        return await PageAsync(rows.OrderByDescending(r => r.CreatedUtc).ThenBy(r => r.Id)
            .Select(r => new { r.Id, r.PostId, r.CommentId, r.PostTitle, r.Content, r.Reason, r.State,
                r.CreatedUtc, r.Resolution, r.ResolvedUtc,
                author = db.Users.Where(u => u.Id == r.AuthorId).Select(u => u.Nickname).FirstOrDefault(),
                reporter = db.Users.Where(u => u.Id == r.ReporterId).Select(u => u.Nickname).FirstOrDefault()
            }), page, ct);
    }

    [HttpGet("content")]
    public async Task<IActionResult> ContentList(string? search, CancellationToken ct, bool comments = false, int page = 1)
    {
        await ModerationService.RequireAdminAsync(db, User.GetUserId(), ct);
        var q = search?.Trim() ?? "";
        if (comments)
        {
            var rows = db.Comments.Where(c => c.Post.BoardId == null && !c.IsAIAnswer && !c.IsGenieGuidance && c.AuthorId != null &&
                (c.Content.Contains(q) || c.Post.Title.Contains(q) || c.Author!.Nickname.Contains(q)));
            return await PageAsync(rows.OrderByDescending(c => c.CreatedAt).ThenBy(c => c.Id)
                .Select(c => new { c.Id, c.PostId, c.Post.Title, c.Content, c.CreatedAt, author = c.Author!.Nickname }), page, ct);
        }
        return await PageAsync(db.Posts.Where(p => p.BoardId == null &&
                (p.Title.Contains(q) || p.Content.Contains(q) || p.Author.Nickname.Contains(q)))
            .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id)
            .Select(p => new { p.Id, postId = p.Id, p.Title, p.Content, p.CreatedAt, author = p.Author.Nickname,
                replyCount = db.VisibleReplies.Count(c => c.PostId == p.Id), p.Zone,
                isPinned = p.Highlight != null && p.Highlight.IsPinned,
                isFeatured = p.Highlight != null && p.Highlight.IsFeatured }), page, ct);
    }

    [HttpGet("actions")]
    public async Task<IActionResult> Actions(string? search, CancellationToken ct, int page = 1)
    {
        await ModerationService.RequireAdminAsync(db, User.GetUserId(), ct);
        var q = search?.Trim() ?? "";
        var rows = from a in db.AdminActions
                   join u in db.Users on a.ActorId equals u.Id
                   where a.Action.Contains(q) || a.Target.Contains(q) || u.Nickname.Contains(q)
                   orderby a.Id descending
                   select new { a.Id, a.Action, a.Target, a.TargetId, a.Reason, a.CreatedUtc, actor = u.Nickname, a.ActorId };
        return await PageAsync(rows, page, ct);
    }

    [HttpPost("users/{id:guid}/{operation}")]
    public async Task<IActionResult> ChangeUser(Guid id, string operation, Decision input, CancellationToken ct)
    {
        await moderation.ChangeUserAsync(User.GetUserId(), id, operation, input.Reason, ct);
        return NoContent();
    }

    [HttpPost("reports/{id:guid}/{operation}")]
    public async Task<IActionResult> Decide(Guid id, string operation, Decision input, CancellationToken ct)
    {
        if (operation is not ("remove" or "dismiss")) return NotFound();
        await moderation.DecideAsync(User.GetUserId(), id, operation == "remove", input.Reason, ct);
        return NoContent();
    }

    [HttpPost("remove")]
    public async Task<IActionResult> Remove(ReportRequest input, CancellationToken ct)
    {
        await moderation.DeleteAsync(User.GetUserId(), input.PostId, input.CommentId, input.Reason, ct);
        return NoContent();
    }
}
