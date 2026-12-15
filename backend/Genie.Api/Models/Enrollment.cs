using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 用户与共享课程之间的选课关系。
/// </summary>
public class Enrollment
{
    public string? DisplayName { get; set; }
    public string? TeacherNote { get; set; }
    public bool IsConfirmed { get; set; } = true;
    [ConcurrencyCheck] public int Revision { get; set; }
    public ICollection<CourseSchedule> Schedules { get; set; } = new List<CourseSchedule>();
    public ImportSnapshot? Snapshot { get; set; }

    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    [ForeignKey(nameof(CourseOffering))]
    public Guid CourseOfferingId { get; set; }

    public EnrollmentStatus Status { get; set; } = EnrollmentStatus.Active;
    public EnrollmentSource Source { get; set; } = EnrollmentSource.Manual;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public User User { get; set; } = null!;
    public CourseOffering CourseOffering { get; set; } = null!;
}
