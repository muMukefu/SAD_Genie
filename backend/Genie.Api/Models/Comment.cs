using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 评论（同时承载人工评论和 AI 回答）
/// </summary>
public class Comment
{
    public AuthorType AuthorType { get; set; }
    public string? AiModelName { get; set; }

    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(Post))]
    public Guid PostId { get; set; }

    /// <summary>
    /// 作者（AI 回答时为 null）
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
    /// 是否 AI 生成（design §3.1：Comment 同时承载人工评论和 AI 回答，AI 回答 AuthorId=null）
    /// </summary>
    public bool IsAIAnswer { get; set; } = false;

    /// <summary>Genie 在无法提供有依据的回答时写入的系统引导。</summary>
    public bool IsGenieGuidance { get; set; }

    /// <summary>
    /// AI 引用来源（JSON 数组，NFR-AI1 要求可溯源）
    /// </summary>
    public string? AISources { get; set; }

    /// <summary>
    /// AI 回答级别（L1 规则 / L2 大模型）
    /// </summary>
    public AILevel? AILevel { get; set; }

    /// <summary>
    /// AI 回答置信度（0–1 依据充分性，design §2.4 / R13）。人工评论为 null。
    /// 用于 BR10 按置信度分级隐藏：<0.7 需 1 次负反馈，0.7–0.85 需 2 次，≥0.85 需 3 次。
    /// </summary>
    public double? Confidence { get; set; }

    /// <summary>
    /// AI 回答复核状态（R11：负反馈后进人工复核队列）。人工评论为 None。
    /// </summary>
    public ReviewStatus ReviewStatus { get; set; } = ReviewStatus.None;

    /// <summary>
    /// 负反馈计数（踩 + 举报，同一用户对同一回答只计一次）。
    /// 隐藏门槛由 Confidence 决定（见 BR10 / R11），不再是固定阈值。
    /// </summary>
    public int NegativeCount { get; set; } = 0;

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
