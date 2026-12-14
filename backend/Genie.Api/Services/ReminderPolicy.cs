using Genie.Api.Enums;
using Genie.Api.Models;

namespace Genie.Api.Services;

public static class ReminderPolicy
{
    public static bool IsEnabled(User user, ReminderChannel channel) => channel switch
    {
        ReminderChannel.InApp => user.InAppRemindersEnabled,
        ReminderChannel.LocalNotification => user.LocalNotificationsEnabled,
        _ => false, // No server push transport is configured.
    };

    public static DateTimeOffset ApplyQuietHours(User user, DateTimeOffset time)
    {
        if (!user.QuietHoursEnabled) return time;
        var offset = TimeSpan.FromMinutes(user.TimezoneOffsetMinutes);
        var local = time.ToOffset(offset);
        var minute = local.Hour * 60 + local.Minute;
        var start = user.QuietHoursStartMinute;
        var end = user.QuietHoursEndMinute;
        var inside = start < end ? minute >= start && minute < end : minute >= start || minute < end;
        if (!inside) return time;
        var result = new DateTimeOffset(local.Year, local.Month, local.Day, end / 60, end % 60, 0, offset);
        return result <= local ? result.AddDays(1) : result;
    }
}
