using System.ComponentModel.DataAnnotations;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 某学年、学期实际开设的一门共享课程。
/// </summary>
public class CourseOffering
{
    [Key]
    public Guid Id { get; set; }

    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(50)]
    public string? Code { get; set; }

    [MaxLength(50)]
    public string? Teacher { get; set; }

    [Required, MaxLength(20)]
    public string AcademicYear { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string Semester { get; set; } = string.Empty;

    /// <summary>
    /// 确认状态（BR1）：Pending 不生成板块、不触发提醒；Confirmed 后激活。
    /// </summary>
    public CourseStatus Status { get; set; } = CourseStatus.Confirmed;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<Enrollment> Enrollments { get; set; } = new List<Enrollment>();
    public ICollection<CourseSchedule> Schedules { get; set; } = new List<CourseSchedule>();
    public ICollection<Todo> Events { get; set; } = new List<Todo>();
    public CourseBoard? CourseBoard { get; set; }
}
