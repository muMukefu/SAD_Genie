using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

public class EventSubscription
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(Event))]
    public Guid EventId { get; set; }

    [ForeignKey(nameof(User))]
    public Guid UserId { get; set; }

    public EventSubscriptionStatus Status { get; set; } = EventSubscriptionStatus.Active;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public CampusEvent Event { get; set; } = null!;
    public User User { get; set; } = null!;
}
