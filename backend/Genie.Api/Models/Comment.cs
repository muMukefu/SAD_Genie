using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 评论（同时承载人工评论和 AI 回答）
/// </summary>
public class Comment
{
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
    /// 是否 AI 生成
    /// </summary>
    public bool IsAI { get; set; } = false;

    /// <summary>
    /// AI 引用来源（JSON 数组，NFR-AI1 要求可溯源）
    /// </summary>
    public string? AISources { get; set; }

    /// <summary>
    /// AI 回答级别（L1 规则 / L2 大模型）
    /// </summary>
    public AILevel? AILevel { get; set; }

    /// <summary>
    /// 负反馈计数（UC16：达 2 次后隐藏）
    /// </summary>
    public int NegativeCount { get; set; } = 0;

    /// <summary>
    /// 是否被隐藏
    /// </summary>
    public bool IsHidden { get; set; } = false;

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public Post Post { get; set; } = null!;
    public User? Author { get; set; }
}
