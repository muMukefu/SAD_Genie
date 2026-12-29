using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 学习交流区评论
/// </summary>
public class Comment
{
    public AuthorType AuthorType { get; set; }

    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(Post))]
    public Guid PostId { get; set; }

    /// <summary>
    /// 作者（系统消息可为空）
    /// </summary>
    [ForeignKey(nameof(User))]
    public Guid? AuthorId { get; set; }

    /// <summary>
    /// 内容
    /// </summary>
    [Required]
    [MaxLength(2000)]
    public string Content { get; set; } = string.Empty;

    /// <summary>
    /// 是否被隐藏
    /// </summary>
    public bool IsHidden { get; set; } = false;

    /// <summary>
    /// 楼中楼根评论 ID。根评论为 null；回复统一挂在根评论下，最多两层。
    /// </summary>
    public Guid? ParentId { get; set; }

    /// <summary>
    /// 具体回复的评论 ID，用于显示“回复 @某某”。根评论为 null。
    /// </summary>
    public Guid? ReplyToCommentId { get; set; }

    /// <summary>
    /// 是否已软删除。删除父评论时保留记录，子回复继续显示。
    /// </summary>
    public bool IsDeleted { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public Post Post { get; set; } = null!;
    public User? Author { get; set; }
}
