using System.ComponentModel.DataAnnotations;

namespace Genie.Api.DTOs.Reminders;

/// <summary>
/// 更新提醒设置（免打扰时段）。时间拆成小时与分钟两个整数，避免客户端拼字符串。
/// </summary>
public class UpdateReminderSettingsRequest : IValidatableObject
{
    public bool QuietHoursEnabled { get; set; }

    /// <summary>
    /// 免打扰开始时间：小时（0～23），默认 22。
    /// </summary>
    [Range(0, 23, ErrorMessage = "开始小时需在 0～23 之间")]
    public int QuietHoursStartHour { get; set; } = 22;

    /// <summary>
    /// 免打扰开始时间：分钟（0～59），默认 0。
    /// </summary>
    [Range(0, 59, ErrorMessage = "开始分钟需在 0～59 之间")]
    public int QuietHoursStartMinute { get; set; }

    /// <summary>
    /// 免打扰结束时间：小时（0～23），默认 6。早于开始时间表示跨午夜。
    /// </summary>
    [Range(0, 23, ErrorMessage = "结束小时需在 0～23 之间")]
    public int QuietHoursEndHour { get; set; } = 6;

    /// <summary>
    /// 免打扰结束时间：分钟（0～59），默认 0。
    /// </summary>
    [Range(0, 59, ErrorMessage = "结束分钟需在 0～59 之间")]
    public int QuietHoursEndMinute { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var start = QuietHoursStartHour * 60 + QuietHoursStartMinute;
        var end = QuietHoursEndHour * 60 + QuietHoursEndMinute;

        if (start == end)
            yield return new ValidationResult("免打扰开始与结束时间不能相同",
                new[]
                {
                    nameof(QuietHoursStartHour), nameof(QuietHoursStartMinute),
                    nameof(QuietHoursEndHour), nameof(QuietHoursEndMinute)
                });
    }
}
