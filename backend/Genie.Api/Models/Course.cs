using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 课程
/// </summary>
public class Course
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    /// <summary>
    /// 课程名
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 教师
    /// </summary>
    [MaxLength(50)]
    public string? Teacher { get; set; }

    /// <summary>
    /// 周次范围，如 "1-16" 或 "1-8,10-16"
    /// </summary>
    [Required]
    [MaxLength(50)]
    public string WeekRange { get; set; } = string.Empty;

    /// <summary>
    /// 星期几（1-7）
    /// </summary>
    [Range(1, 7)]
    public int DayOfWeek { get; set; }

    /// <summary>
    /// 开始节次
    /// </summary>
    [Range(1, 20)]
    public int StartPeriod { get; set; }

    /// <summary>
    /// 结束节次
    /// </summary>
    [Range(1, 20)]
    public int EndPeriod { get; set; }

    /// <summary>
    /// 教室
    /// </summary>
    [MaxLength(50)]
    public string? Classroom { get; set; }

    /// <summary>
    /// 确认状态（BR1：Pending 不触发提醒、不生成板块）
    /// </summary>
    public CourseStatus Status { get; set; } = CourseStatus.Pending;

    /// <summary>
    /// 是否与其他课程时间冲突
    /// </summary>
    public bool IsConflicted { get; set; } = false;

    /// <summary>
    /// 数据来源（BR2：Manual 优先于 ICS）
    /// </summary>
    public CourseSource Source { get; set; } = CourseSource.Manual;

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public User User { get; set; } = null!;
    public ICollection<DDL> DDLs { get; set; } = new List<DDL>();
    public CourseBoard? CourseBoard { get; set; }
    public ICollection<ReminderLog> ReminderLogs { get; set; } = new List<ReminderLog>();
}
