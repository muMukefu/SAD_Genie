namespace Genie.Api.Models;

public enum ReportState { Pending, Dismissed, Removed, Withdrawn }

// 举报与日志独立保留，删除原帖后仍可追溯处理结果。
public sealed class ForumReport
{
    public Guid Id { get; set; }
    public Guid ReporterId { get; set; }
    public Guid PostId { get; set; }
    public Guid? CommentId { get; set; }
    public Guid AuthorId { get; set; }
    public string PostTitle { get; set; } = "";
    public string Content { get; set; } = "";
    public string Reason { get; set; } = "";
    public ReportState State { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedUtc { get; set; }
    public Guid? ResolvedBy { get; set; }
    public string? Resolution { get; set; }
}

public sealed class AdminAction
{
    public long Id { get; set; }
    public Guid ActorId { get; set; }
    public string Action { get; set; } = "";
    public Guid TargetId { get; set; }
    public string Target { get; set; } = "";
    public string? Reason { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
