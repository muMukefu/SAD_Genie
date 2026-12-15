using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 待办事项（design §3.1/R12：原 DDL 升级为通用待办 Todo）。
/// 统一表示作业、考试、答辩、讲座与自定义待办；与课表（固定重复日程）分离，为一次性事项。
/// </summary>
[Table("Todos")]
public class Todo
{
    public Guid? LinkedEnrollmentId { get; set; }
    public Enrollment? LinkedEnrollment { get; set; }
    public bool IsDeleted { get; set; }
    [Key]
    public Guid Id { get; set; }

    public TodoType Type { get; set; }
    public EventScope Scope { get; set; }

    [Required, MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(4000)]
    public string? Description { get; set; }

    public DateTimeOffset? StartTime { get; set; }
    public DateTimeOffset? EndTime { get; set; }
    public DateTimeOffset? DueTime { get; set; }

    [MaxLength(200)]
    public string? Location { get; set; }

    public TodoPriority Priority { get; set; } = TodoPriority.Medium;

    public TodoStatus Status { get; set; } = TodoStatus.Published;
    public EventSourceType SourceType { get; set; } = EventSourceType.Manual;

    [MaxLength(500)]
    public string? SourceUrl { get; set; }

    public DateTimeOffset? LastVerifiedAt { get; set; }

    [ForeignKey(nameof(CourseOffering))]
    public Guid? CourseOfferingId { get; set; }

    [ForeignKey(nameof(Owner))]
    public Guid? OwnerUserId { get; set; }

    [ForeignKey(nameof(CreatedBy))]
    public Guid CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public CourseOffering? CourseOffering { get; set; }
    public User? Owner { get; set; }
    public User CreatedBy { get; set; } = null!;
    public ICollection<EventSubscription> Subscriptions { get; set; } = new List<EventSubscription>();
    public ICollection<ReminderDelivery> ReminderDeliveries { get; set; } = new List<ReminderDelivery>();
}
