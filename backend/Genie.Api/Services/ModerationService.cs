using Genie.Api.Common;
using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public sealed class ModerationService(GenieDbContext db)
{
    public static async Task RequireAdminAsync(GenieDbContext db, Guid actor, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == actor && u.Role == UserRole.Admin, ct))
            throw new DomainException("需要管理员权限，请重新登录", 403);
    }

    public static void Log(GenieDbContext db, Guid actor, string action, Guid targetId, string target, string? reason = null)
        => db.AdminActions.Add(new AdminAction
        {
            ActorId = actor, Action = action, TargetId = targetId, Target = target, Reason = reason
        });

    private static string Reason(string? input)
    {
        var reason = input?.Trim();
        return reason is { Length: >= 1 and <= 300 } ? reason : throw new DomainException("请填写 1–300 字的原因");
    }

    public async Task ReportAsync(Guid reporter, Guid postId, Guid? commentId, string? reason, CancellationToken ct)
    {
        var text = Reason(reason);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var post = await db.Posts.AsNoTracking().SingleOrDefaultAsync(p => p.Id == postId &&
            (p.BoardId == null || db.Enrollments.Any(e => e.CourseOfferingId == p.Board!.CourseOfferingId &&
             e.UserId == reporter && e.IsConfirmed && e.Status == EnrollmentStatus.Active)), ct)
            ?? throw new DomainException("帖子不存在或不可访问", 404);
        var author = post.AuthorId;
        var content = post.Content;
        if (commentId.HasValue)
        {
            var comment = await db.Comments.AsNoTracking().SingleOrDefaultAsync(c => c.Id == commentId &&
                c.PostId == postId && !c.IsHidden && !c.IsAIAnswer && !c.IsGenieGuidance && c.AuthorId != null, ct)
                ?? throw new DomainException("评论不存在或不能举报", 404);
            author = comment.AuthorId!.Value;
            content = comment.Content;
        }
        if (reporter == author) throw new DomainException("不能举报自己的内容");
        if (await db.ForumReports.AnyAsync(r => r.ReporterId == reporter && r.PostId == postId && r.CommentId == commentId, ct))
            throw new DomainException("你已举报过这条内容", 409);
        db.ForumReports.Add(new ForumReport { ReporterId = reporter, PostId = postId, CommentId = commentId,
            AuthorId = author, Content = content, PostTitle = post.Title, Reason = text });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DecideAsync(Guid actor, Guid reportId, bool remove, string? reason, CancellationToken ct)
    {
        var note = Reason(reason);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RequireAdminAsync(db, actor, ct);
        var report = await db.ForumReports.SingleOrDefaultAsync(r => r.Id == reportId && r.State == ReportState.Pending, ct)
            ?? throw new DomainException("该举报已处理或不存在", 409);
        if (remove)
            await RemoveAsync(actor, report.PostId, report.CommentId, note, ct);
        else
            Resolve(report, actor, ReportState.Dismissed, note);
        Log(db, actor, remove ? "采纳举报" : "驳回举报", report.Id, report.PostTitle, note);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteAsync(Guid actor, Guid postId, Guid? commentId, string? reason, CancellationToken ct)
    {
        var note = Reason(reason);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RequireAdminAsync(db, actor, ct);
        if (!await db.Posts.AnyAsync(p => p.Id == postId && p.BoardId == null, ct))
            throw new DomainException("公共帖子不存在", 404);
        await RemoveAsync(actor, postId, commentId, note, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task RemoveAsync(Guid actor, Guid postId, Guid? commentId, string note, CancellationToken ct)
    {
        var post = await db.Posts.SingleOrDefaultAsync(p => p.Id == postId, ct)
            ?? throw new DomainException("帖子已删除", 404);
        if (commentId.HasValue)
        {
            var comment = await db.Comments.SingleOrDefaultAsync(c => c.Id == commentId && c.PostId == postId &&
                !c.IsAIAnswer && !c.IsGenieGuidance && c.AuthorId != null, ct)
                ?? throw new DomainException("评论不存在或应通过 AI 复核处理", 404);
            db.Comments.Remove(comment);
            post.ReplyCount = Math.Max(0, post.ReplyCount - 1);
            post.HasHumanReply = await db.Comments.AnyAsync(c => c.PostId == postId && c.Id != comment.Id &&
                c.AuthorId != null && !c.IsHidden && !c.IsAIAnswer && !c.IsGenieGuidance, ct);
            Log(db, actor, "删除评论", comment.Id, post.Title, note);
        }
        else
        {
            db.Posts.Remove(post);
            Log(db, actor, "删除帖子", post.Id, post.Title, note);
        }
        await CloseReportsAsync(db, postId, commentId, actor, ReportState.Removed, note, ct);
    }

    public static async Task CloseReportsAsync(GenieDbContext db, Guid postId, Guid? commentId, Guid actor,
        ReportState state, string note, CancellationToken ct)
    {
        var reports = await db.ForumReports.Where(r => r.PostId == postId && r.State == ReportState.Pending &&
            (commentId == null || r.CommentId == commentId)).ToListAsync(ct);
        foreach (var report in reports) Resolve(report, actor, state, note);
    }

    private static void Resolve(ForumReport report, Guid actor, ReportState state, string note)
    {
        report.State = state;
        report.ResolvedUtc = DateTime.UtcNow;
        report.ResolvedBy = actor;
        report.Resolution = note;
    }

    public async Task ChangeUserAsync(Guid actor, Guid userId, string action, string? reason, CancellationToken ct)
    {
        var note = Reason(reason);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await RequireAdminAsync(db, actor, ct);
        if (actor == userId) throw new DomainException("不能对自己的账号执行此操作", 403);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, ct)
            ?? throw new DomainException("用户不存在", 404);
        string label;
        switch (action)
        {
            case "mute" when user.Role == UserRole.Student && !user.IsMuted:
                user.IsMuted = true;
                user.MuteReason = note;
                label = "禁言";
                break;
            case "unmute" when user.IsMuted:
                user.IsMuted = false;
                user.MuteReason = null;
                label = "解除禁言";
                break;
            case "promote" when user.Role == UserRole.Student && !user.IsMuted:
                user.Role = UserRole.Admin;
                label = "设为管理员";
                break;
            case "demote" when user.Role == UserRole.Admin:
                user.Role = UserRole.Student;
                label = "设为学生";
                break;
            default:
                throw new DomainException("当前账号状态不支持该操作，请刷新后重试", 409);
        }
        user.UpdatedAt = DateTimeOffset.UtcNow;
        Log(db, actor, label, userId, user.Nickname, note);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
