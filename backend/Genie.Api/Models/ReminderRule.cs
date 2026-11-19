using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

public class ReminderRule
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    public CampusEventType EventType { get; set; }

    [Range(0, 525600)]
    public int OffsetMinutes { get; set; }

    public ReminderChannel Channel { get; set; } = ReminderChannel.LocalNotification;
    public bool Enabled { get; set; } = true;
    public bool RespectQuietHours { get; set; } = true;

    public User User { get; set; } = null!;
}
