namespace Genie.Api.Models;

public enum GenieNegativeFeedbackKind
{
    Dislike,
    Report
}

public sealed class GenieCommentFeedback
{
    public Guid CommentId { get; set; }
    public Guid UserId { get; set; }
    public GenieNegativeFeedbackKind Kind { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
