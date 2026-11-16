using Genie.Api.Enums;

namespace Genie.Api.DTOs.Reminders;

public record ReminderRuleResponse(
    Guid Id,
    CampusEventType EventType,
    int OffsetMinutes,
    ReminderChannel Channel,
    bool Enabled,
    bool RespectQuietHours);
