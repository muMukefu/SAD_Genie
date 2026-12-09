using Genie.Api.DTOs.Reminders;
using Genie.Api.Extensions;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/reminders")]
public class RemindersController : ControllerBase
{
    private readonly IReminderService _reminderService;

    public RemindersController(IReminderService reminderService) => _reminderService = reminderService;

    /// <summary>
    /// 客户端同步待注册的本地通知（含已到点、需立即触发的记录）。
    /// </summary>
    [HttpGet("pending")]
    public async Task<ActionResult<IReadOnlyList<ReminderDeliveryResponse>>> GetPending(
        CancellationToken cancellationToken)
    {
        return Ok(await _reminderService.GetPendingAsync(User.GetUserId(), cancellationToken));
    }

    /// <summary>
    /// 客户端回传：本地通知已触发。
    /// </summary>
    [HttpPost("{deliveryId:guid}/triggered")]
    public async Task<IActionResult> MarkTriggered(Guid deliveryId, CancellationToken cancellationToken)
    {
        return await _reminderService.MarkTriggeredAsync(User.GetUserId(), deliveryId, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    /// <summary>
    /// 稍后提醒：把该条提醒推迟 N 分钟。
    /// </summary>
    [HttpPost("{deliveryId:guid}/snooze")]
    public async Task<IActionResult> Snooze(Guid deliveryId, SnoozeReminderRequest request,
        CancellationToken cancellationToken)
    {
        return await _reminderService.SnoozeAsync(User.GetUserId(), deliveryId, request.SnoozeMinutes, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    /// <summary>
    /// 我的提醒规则（按事件类型）。
    /// </summary>
    [HttpGet("rules")]
    public async Task<ActionResult<IReadOnlyList<ReminderRuleResponse>>> GetRules(CancellationToken cancellationToken)
    {
        return Ok(await _reminderService.GetRulesAsync(User.GetUserId(), cancellationToken));
    }

    /// <summary>
    /// 整体替换某事件类型的提醒规则，并重建受影响事件的提醒计划。
    /// </summary>
    [HttpPut("rules")]
    public async Task<ActionResult<IReadOnlyList<ReminderRuleResponse>>> ReplaceRules(
        UpsertReminderRulesRequest request, CancellationToken cancellationToken)
    {
        return Ok(await _reminderService.ReplaceRulesAsync(User.GetUserId(), request, cancellationToken));
    }

    /// <summary>
    /// 提醒日志（已触发/失败），按计划时间倒序。
    /// </summary>
    [HttpGet("logs")]
    public async Task<ActionResult<IReadOnlyList<ReminderDeliveryResponse>>> GetLogs(
        [FromQuery] Guid? eventId, [FromQuery] int limit = 100, CancellationToken cancellationToken = default)
    {
        return Ok(await _reminderService.GetLogsAsync(User.GetUserId(), eventId, Math.Clamp(limit, 1, 500),
            cancellationToken));
    }

    /// <summary>
    /// 免打扰时段等提醒设置。
    /// </summary>
    [HttpGet("settings")]
    public async Task<ActionResult<ReminderSettingsResponse>> GetSettings(CancellationToken cancellationToken)
    {
        var settings = await _reminderService.GetSettingsAsync(User.GetUserId(), cancellationToken);
        return settings is null ? NotFound() : Ok(settings);
    }

    /// <summary>
    /// 更新提醒设置；时段变化后会重建该用户的提醒计划。
    /// </summary>
    [HttpPut("settings")]
    public async Task<ActionResult<ReminderSettingsResponse>> UpdateSettings(
        UpdateReminderSettingsRequest request, CancellationToken cancellationToken)
    {
        var settings = await _reminderService.UpdateSettingsAsync(User.GetUserId(), request, cancellationToken);
        return settings is null ? NotFound() : Ok(settings);
    }
}
