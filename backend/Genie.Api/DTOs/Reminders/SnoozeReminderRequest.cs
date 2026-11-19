using System.ComponentModel.DataAnnotations;

namespace Genie.Api.DTOs.Reminders;

public class SnoozeReminderRequest
{
    /// <summary>
    /// 稍后提醒的分钟数，1～1440。
    /// </summary>
    [Range(1, 1440)]
    public int SnoozeMinutes { get; set; } = 10;
}
