using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// ICS 导入历史（BR11：导入留痕可追溯）
/// </summary>
public class ImportHistory
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    /// <summary>
    /// ICS 来源（链接地址或文件名）
    /// </summary>
    [Required]
    [MaxLength(500)]
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// 导入结果：Success / Failed / Partial
    /// </summary>
    public ImportStatus Status { get; set; }

    /// <summary>
    /// 失败原因（失败时填写）
    /// </summary>
    [MaxLength(500)]
    public string? Detail { get; set; }

    /// <summary>
    /// 成功导入的课程数
    /// </summary>
    public int ImportedCount { get; set; } = 0;

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public User User { get; set; } = null!;
}
