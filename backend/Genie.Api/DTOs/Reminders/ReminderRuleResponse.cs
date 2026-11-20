using Genie.Api.Enums;

namespace Genie.Api.DTOs.Reminders;

public record ReminderRuleResponse(
    Guid Id,
    TodoType Type,
    int OffsetMinutes,
    ReminderChannel Channel,
    bool Enabled,
    bool RespectQuietHours);
