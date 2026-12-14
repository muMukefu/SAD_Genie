using Genie.Api.Enums;

namespace Genie.Api.Models;

public sealed class ClassReminderDelivery
{
    public Guid Id { get; set; }
    public Guid ScheduleId { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset ClassStartTime { get; set; }
    public DateTimeOffset PlannedTime { get; set; }
    public DateTimeOffset ScheduledTime { get; set; }
    public DateTimeOffset? ActualTime { get; set; }
    public ReminderChannel Channel { get; set; }
    public ReminderDeliveryStatus Status { get; set; } = ReminderDeliveryStatus.Pending;
    public CourseSchedule Schedule { get; set; } = null!;
    public User User { get; set; } = null!;
}
