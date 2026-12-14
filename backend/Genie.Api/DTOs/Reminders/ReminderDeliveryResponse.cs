using Genie.Api.Enums;

namespace Genie.Api.DTOs.Reminders;

public record ReminderDeliveryResponse(
    Guid Id,
    Guid EventId,
    string EventTitle,
    TodoType Type,
    ReminderChannel Channel,
    DateTimeOffset ScheduledTime,
    ReminderDeliveryStatus Status)
{
    public string Kind { get; init; } = "Todo";
    public Guid? CourseOfferingId { get; init; }
    public DateTimeOffset? ClassStartTime { get; init; }
}
