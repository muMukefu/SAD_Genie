using System.ComponentModel.DataAnnotations;
using Genie.Api.Enums;

namespace Genie.Api.DTOs.Reminders;

/// <summary>
/// 整体替换某事件类型的提醒规则。
/// 例如 Exam：[{10080, LocalNotification}, {1440, LocalNotification}, {120, LocalNotification}]
/// </summary>
public class UpsertReminderRulesRequest : IValidatableObject
{
    public CampusEventType EventType { get; set; }

    [Required, MinLength(1)]
    public List<ReminderRuleItem> Rules { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Rules.Any(rule => rule.OffsetMinutes < 0 || rule.OffsetMinutes > 525600))
            yield return new ValidationResult("提前量需在 0～525600 分钟之间（一年）", new[] { nameof(Rules) });
    }
}

public class ReminderRuleItem
{
    [Range(0, 525600)]
    public int OffsetMinutes { get; set; }

    public ReminderChannel Channel { get; set; } = ReminderChannel.LocalNotification;
}
