namespace Genie.Api.Models;

public sealed class CourseFollow
{
    public Guid UserId { get; set; }
    public Guid CourseOfferingId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public sealed class PostHighlight
{
    public Guid PostId { get; set; }
    public bool IsPinned { get; set; }
    public bool IsFeatured { get; set; }
}

public sealed class ForumActivity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActorId { get; set; }
    public User Actor { get; set; } = null!;
    public Guid PostId { get; set; }
    public Post Post { get; set; } = null!;
    // A null comment denotes a like. The recipient is always the post author.
    public Guid? CommentId { get; set; }
    public Comment? Comment { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; set; }
}
