namespace Genie.Api.DTOs.Reminders;

public record ReminderSettingsResponse(
    bool QuietHoursEnabled,
    int QuietHoursStartHour,
    int QuietHoursStartMinute,
    int QuietHoursEndHour,
    int QuietHoursEndMinute);
