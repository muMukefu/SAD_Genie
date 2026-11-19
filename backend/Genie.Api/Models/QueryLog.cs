using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// Genie 查询日志（评测埋点：意图、回答类型、是否成功、耗时、用户反馈）。
/// </summary>
public class QueryLog
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    [Required, MaxLength(2000)]
    public string Question { get; set; } = string.Empty;

    public GenieIntent Intent { get; set; }
    public GenieAnswerType AnswerType { get; set; }

    /// <summary>
    /// 是否按预期处理（意图识别 + 产出确定性回答；拒答/未知记为 false）。
    /// </summary>
    public bool WasSuccessful { get; set; }

    public int ResponseTimeMs { get; set; }

    /// <summary>
    /// 引用的来源标签（逗号分隔）。
    /// </summary>
    [MaxLength(1000)]
    public string? References { get; set; }

    /// <summary>
    /// 用户反馈：点赞 / 点踩（null 未反馈）。
    /// </summary>
    public bool? UserFeedback { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public User User { get; set; } = null!;
}
