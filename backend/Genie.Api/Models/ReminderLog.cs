using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 提醒日志（BR5：用于排查漏提醒）
/// </summary>
public class ReminderLog
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    /// <summary>
    /// 关联课程（上课提醒时填写）
    /// </summary>
    [ForeignKey(nameof(Course))]
    public Guid? CourseId { get; set; }

    /// <summary>
    /// 关联 DDL（DDL 提醒时填写）
    /// </summary>
    [ForeignKey(nameof(DDL))]
    public Guid? DDLId { get; set; }

    /// <summary>
    /// 提醒类型：Class / DDL
    /// </summary>
    public ReminderType Type { get; set; }

    /// <summary>
    /// 计划触发时间
    /// </summary>
    public DateTime ScheduledTime { get; set; }

    /// <summary>
    /// 实际触发时间
    /// </summary>
    public DateTime? ActualTime { get; set; }

    /// <summary>
    /// 状态：Pending / Triggered / Failed
    /// </summary>
    public ReminderStatus Status { get; set; } = ReminderStatus.Pending;

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public User User { get; set; } = null!;
    public Course? Course { get; set; }
    public DDL? DDL { get; set; }
}
