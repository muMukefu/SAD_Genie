using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 统一表示作业、考试、讲座、调课与个人任务。
/// </summary>
public class CampusEvent
{
    [Key]
    public Guid Id { get; set; }

    public CampusEventType EventType { get; set; }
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

    [Range(0, 3)]
    public int Priority { get; set; } = 1;

    public CampusEventStatus Status { get; set; } = CampusEventStatus.Published;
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
