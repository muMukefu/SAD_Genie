namespace Genie.Api.DTOs.Reminders;

public record ReminderSettingsResponse(
    bool QuietHoursEnabled,
    int QuietHoursStartHour,
    int QuietHoursStartMinute,
    int QuietHoursEndHour,
    int QuietHoursEndMinute,
    bool InAppRemindersEnabled = true,
    bool LocalNotificationsEnabled = true,
    bool ClassRemindersEnabled = false,
    string? ReminderAcademicYear = null,
    string? ReminderSemester = null,
    DateOnly? FirstWeekMonday = null,
    int ClassReminderOffsetMinutes = 15,
    global::Genie.Api.Enums.ReminderChannel ClassReminderChannel = global::Genie.Api.Enums.ReminderChannel.InApp);
