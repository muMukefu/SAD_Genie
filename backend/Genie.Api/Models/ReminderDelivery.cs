using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

public class ReminderDelivery
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(Event))]
    public Guid EventId { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    [ForeignKey(nameof(ReminderRule))]
    public Guid? ReminderRuleId { get; set; }

    public ReminderChannel Channel { get; set; } = ReminderChannel.LocalNotification;
    public DateTimeOffset ScheduledTime { get; set; }
    public DateTimeOffset? ActualTime { get; set; }
    public ReminderDeliveryStatus Status { get; set; } = ReminderDeliveryStatus.Pending;

    [MaxLength(500)]
    public string? FailureReason { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public CampusEvent Event { get; set; } = null!;
    public User User { get; set; } = null!;
    public ReminderRule? ReminderRule { get; set; }
}
