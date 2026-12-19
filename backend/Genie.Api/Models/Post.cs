using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 帖子
/// </summary>
public class Post
{
    public bool? AiReplyEnabled { get; set; }
    public int? AiReplyDelayMinutes { get; set; }
    public DateTime? AiReplyDueAt { get; set; }
    public AiReplyState AiReplyState { get; set; }
    public string? AiReplySkipReason { get; set; }
    public string? AiJobId { get; set; }
    [ConcurrencyCheck]
    public Guid AiPlanId { get; set; }

    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(CourseBoard))]
    public Guid? BoardId { get; set; }

    [ForeignKey(nameof(User))]
    public Guid AuthorId { get; set; }

    /// <summary>
    /// 标题
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// 正文（纯文本，≤2000 字）
    /// </summary>
    [Required]
    [MaxLength(2000)]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// 分区：QnA（学习问答）/ Casual（闲聊分享）
    /// </summary>
    public PostZone Zone { get; set; } = PostZone.QnA;

    /// <summary>
    /// 教学周（QnA 分区自动附加，作为 Genie 上下文）
    /// </summary>
    public int? TeachingWeek { get; set; }

    /// <summary>
    /// 回复数（冗余字段）
    /// </summary>
    public int ReplyCount { get; set; } = 0;

    /// <summary>
    /// 是否有人工回复（Genie 触发条件：30 分钟无人回复）
    /// </summary>
    public bool HasHumanReply { get; set; } = false;

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public CourseBoard? Board { get; set; }
    public PostHighlight? Highlight { get; set; }
    public ICollection<PostCourseTag> Tags { get; set; } = new List<PostCourseTag>();
    public User Author { get; set; } = null!;
    public ICollection<Comment> Comments { get; set; } = new List<Comment>();
    public ICollection<PostLike> Likes { get; set; } = new List<PostLike>();
}

public sealed class PostCourseTag
{
    public Guid PostId { get; set; }
    public Guid CourseOfferingId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public Post Post { get; set; } = null!;
    public CourseOffering CourseOffering { get; set; } = null!;
}
