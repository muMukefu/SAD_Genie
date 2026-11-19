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

    [HttpGet("pending")]
    public async Task<ActionResult<IReadOnlyList<ReminderDeliveryResponse>>> GetPending(
        CancellationToken cancellationToken)
    {
        return Ok(await _reminderService.GetPendingAsync(User.GetUserId(), cancellationToken));
    }

    [HttpPost("{deliveryId:guid}/triggered")]
    public async Task<IActionResult> MarkTriggered(Guid deliveryId, CancellationToken cancellationToken)
    {
        return await _reminderService.MarkTriggeredAsync(User.GetUserId(), deliveryId, cancellationToken)
            ? NoContent()
            : NotFound();
    }
}
