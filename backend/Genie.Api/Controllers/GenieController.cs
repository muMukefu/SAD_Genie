using Genie.Api.DTOs.Genie;
using Genie.Api.Extensions;
using Genie.Api.Services.Genie;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/genie")]
public class GenieController : ControllerBase
{
    private readonly IGenieQueryService _genieQueryService;

    public GenieController(IGenieQueryService genieQueryService) => _genieQueryService = genieQueryService;

    /// <summary>
    /// Genie 结构化查询：课程安排、考试、DDL、讲座、地点、调课等事实类问题。
    /// tzOffsetMinutes 为客户端相对 UTC 的分钟偏移（默认 +08:00 北京时间）。
    /// </summary>
    [HttpPost("query")]
    public async Task<ActionResult<GenieQueryResponse>> Query(
        GenieQueryRequest request, [FromQuery] int tzOffsetMinutes = 480,
        CancellationToken cancellationToken = default)
    {
        var response = await _genieQueryService.QueryAsync(User.GetUserId(), request.Question,
            Math.Clamp(tzOffsetMinutes, -720, 840), cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// 用户反馈（点赞/点踩），用于评测与阈值校准。
    /// </summary>
    [HttpPost("query/{logId:guid}/feedback")]
    public async Task<IActionResult> Feedback(Guid logId, GenieFeedbackRequest request,
        CancellationToken cancellationToken)
    {
        return await _genieQueryService.RecordFeedbackAsync(User.GetUserId(), logId,
            request.Liked ?? false, cancellationToken)
            ? NoContent()
            : NotFound();
    }
}
