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
    private readonly ITodoService _eventService;

    public CoursesController(ICourseService courseService, ITodoService eventService)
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
    public async Task<ActionResult<IReadOnlyList<TodoResponse>>> GetEvents(
        Guid courseId, [FromQuery] TodoType? type, CancellationToken cancellationToken)
    {
        if (!await _courseService.IsEnrolledAsync(User.GetUserId(), courseId, cancellationToken))
            return NotFound();

        return Ok(await _eventService.GetVisibleAsync(User.GetUserId(), type, null, null,
            courseId, null, null, cancellationToken));
    }

    /// <summary>
    /// 确认课程（BR1）：Pending → Confirmed，生成板块并触发提醒。仅已选课成员可操作。
    /// </summary>
    [HttpPost("{courseId:guid}/confirm")]
    public async Task<ActionResult<CourseResponse>> Confirm(Guid courseId, CancellationToken cancellationToken)
    {
        var result = await _courseService.ConfirmAsync(User.GetUserId(), courseId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 获取课程排课（课表网格）。仅已选课成员可见。
    /// </summary>
    [HttpGet("{courseId:guid}/schedule")]
    public async Task<ActionResult<IReadOnlyList<CourseScheduleResponse>>> GetSchedule(Guid courseId, CancellationToken cancellationToken)
    {
        var result = await _courseService.GetScheduleAsync(User.GetUserId(), courseId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 更新课程（部分更新，null 字段不修改）。仅已选课成员可操作。
    /// </summary>
    [HttpPut("{courseId:guid}")]
    public async Task<ActionResult<CourseResponse>> Update(Guid courseId, [FromBody] UpdateCourseRequest request, CancellationToken cancellationToken)
    {
        var result = await _courseService.UpdateAsync(User.GetUserId(), courseId, request, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 删除/退课：当前用户退课；若退课后无人选课则级联清理课程本体。
    /// </summary>
    [HttpDelete("{courseId:guid}")]
    public async Task<IActionResult> Delete(Guid courseId, CancellationToken cancellationToken)
    {
        var ok = await _courseService.DeleteAsync(User.GetUserId(), courseId, cancellationToken);
        return ok ? NoContent() : NotFound();
    }
}
