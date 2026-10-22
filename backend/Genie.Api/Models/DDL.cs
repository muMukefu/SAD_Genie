using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Genie.Api.Models;

/// <summary>
/// 作业截止（DDL）
/// </summary>
public class DDL
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(Course))]
    public Guid CourseId { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    /// <summary>
    /// 作业标题
    /// </summary>
    [Required]
    [MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    /// <summary>
    /// 截止时间
    /// </summary>
    public DateTime DueTime { get; set; }

    /// <summary>
    /// 提醒提前量，默认 "24h,6h,1h"
    /// </summary>
    [MaxLength(100)]
    public string ReminderAdvance { get; set; } = "24h,6h,1h";

    /// <summary>
    /// 是否完成/归档
    /// </summary>
    public bool IsCompleted { get; set; } = false;

    /// <summary>
    /// 来源（Manual / Canvas，迭代二支持 Canvas）
    /// </summary>
    [MaxLength(20)]
    public string Source { get; set; } = "Manual";

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public Course Course { get; set; } = null!;
    public User User { get; set; } = null!;
    public ICollection<ReminderLog> ReminderLogs { get; set; } = new List<ReminderLog>();
}
