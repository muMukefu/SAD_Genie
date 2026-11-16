using Genie.Api.DTOs.Courses;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Extensions;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/courses")]
public class CoursesController : ControllerBase
{
    private readonly ICourseService _courseService;
    private readonly ICampusEventService _eventService;

    public CoursesController(ICourseService courseService, ICampusEventService eventService)
    {
        _courseService = courseService;
        _eventService = eventService;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CourseResponse>>> GetMine(CancellationToken cancellationToken)
    {
        return Ok(await _courseService.GetMineAsync(User.GetUserId(), cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<CourseResponse>> Create(CreateCourseRequest request, CancellationToken cancellationToken)
    {
        var course = await _courseService.CreateAsync(User.GetUserId(), request, cancellationToken);
        return CreatedAtAction(nameof(GetMine), new { }, course);
    }

    [HttpPost("{courseId:guid}/enroll")]
    public async Task<IActionResult> Enroll(Guid courseId, CancellationToken cancellationToken)
    {
        return await _courseService.EnrollAsync(User.GetUserId(), courseId, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    /// <summary>
    /// 课程内事件（考试/作业/调课），仅已加入课程的学生可见。
    /// </summary>
    [HttpGet("{courseId:guid}/events")]
    public async Task<ActionResult<IReadOnlyList<CampusEventResponse>>> GetEvents(
        Guid courseId, [FromQuery] CampusEventType? eventType, CancellationToken cancellationToken)
    {
        if (!await _courseService.IsEnrolledAsync(User.GetUserId(), courseId, cancellationToken))
            return NotFound();

        return Ok(await _eventService.GetVisibleAsync(User.GetUserId(), eventType, null, null,
            courseId, null, null, cancellationToken));
    }
}
