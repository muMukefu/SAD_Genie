using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Extensions;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/events")]
public class EventsController : ControllerBase
{
    private readonly ICampusEventService _eventService;

    public EventsController(ICampusEventService eventService) => _eventService = eventService;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CampusEventResponse>>> GetVisible(
        [FromQuery] CampusEventType? eventType,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] Guid? courseId,
        [FromQuery] EventScope? scope,
        [FromQuery] CampusEventStatus? status,
        CancellationToken cancellationToken)
    {
        return Ok(await _eventService.GetVisibleAsync(User.GetUserId(), eventType, from, to,
            courseId, scope, status, cancellationToken));
    }

    [HttpGet("{eventId:guid}")]
    public async Task<ActionResult<CampusEventResponse>> Get(Guid eventId, CancellationToken cancellationToken)
    {
        var campusEvent = await _eventService.GetAsync(User.GetUserId(), eventId, cancellationToken);
        return campusEvent is null ? NotFound() : Ok(campusEvent);
    }

    [HttpPost]
    public async Task<ActionResult<CampusEventResponse>> Create(
        CreateCampusEventRequest request, CancellationToken cancellationToken)
    {
        var campusEvent = await _eventService.CreateAsync(User.GetUserId(), request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { eventId = campusEvent.Id }, campusEvent);
    }

    [HttpPut("{eventId:guid}")]
    public async Task<ActionResult<CampusEventResponse>> Update(
        Guid eventId, UpdateCampusEventRequest request, CancellationToken cancellationToken)
    {
        var campusEvent = await _eventService.UpdateAsync(User.GetUserId(), eventId, request, cancellationToken);
        return campusEvent is null ? NotFound() : Ok(campusEvent);
    }

    [HttpDelete("{eventId:guid}")]
    public async Task<IActionResult> Delete(Guid eventId, CancellationToken cancellationToken)
    {
        return await _eventService.DeleteAsync(User.GetUserId(), eventId, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    /// <summary>
    /// 标记事件完成：撤销全部待触发提醒，已完成的作业/考试不再提醒。
    /// </summary>
    [HttpPost("{eventId:guid}/complete")]
    public async Task<ActionResult<CampusEventResponse>> Complete(Guid eventId, CancellationToken cancellationToken)
    {
        var campusEvent = await _eventService.CompleteAsync(User.GetUserId(), eventId, cancellationToken);
        return campusEvent is null ? NotFound() : Ok(campusEvent);
    }

    [HttpPost("{eventId:guid}/subscribe")]
    public async Task<IActionResult> Subscribe(Guid eventId, CancellationToken cancellationToken)
    {
        return await _eventService.SubscribeAsync(User.GetUserId(), eventId, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    [HttpDelete("{eventId:guid}/subscribe")]
    public async Task<IActionResult> Unsubscribe(Guid eventId, CancellationToken cancellationToken)
    {
        return await _eventService.UnsubscribeAsync(User.GetUserId(), eventId, cancellationToken)
            ? NoContent()
            : NotFound();
    }
}
