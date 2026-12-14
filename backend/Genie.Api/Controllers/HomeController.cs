using Genie.Api.DTOs.Home;
using Genie.Api.Enums;
using Genie.Api.Extensions;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/home")]
public class HomeController : ControllerBase
{
    private readonly IHomeService _homeService;

    public HomeController(IHomeService homeService) => _homeService = homeService;

    /// <summary>
    /// 首页时间线：下一节课 + 今天需要关注 + 即将发生。
    /// tzOffsetMinutes 为客户端相对 UTC 的分钟偏移（默认 +08:00 北京时间）。
    /// </summary>
    [HttpGet("timeline")]
    public async Task<ActionResult<HomeTimelineResponse>> GetTimeline(
        [FromQuery] int tzOffsetMinutes = 480, CancellationToken cancellationToken = default)
    {
        return Ok(await _homeService.GetTimelineAsync(User.GetUserId(),
            Math.Clamp(tzOffsetMinutes, -720, 840), cancellationToken));
    }

    /// <summary>
    /// 首页日程：按天返回未来 days 天（1-7，前端提供 1/3/7 三档）的课程与待办，待办可按类型过滤。
    /// 课程要用教学周锚点换算具体日期，缺少锚点的学期会出现在 missingCalendars 中。
    /// </summary>
    [HttpGet("agenda")]
    public async Task<ActionResult<HomeAgendaResponse>> GetAgenda(
        [FromQuery] int days = 7,
        [FromQuery] TodoType? type = null,
        [FromQuery] int tzOffsetMinutes = 480,
        CancellationToken cancellationToken = default)
    {
        return Ok(await _homeService.GetAgendaAsync(User.GetUserId(),
            Math.Clamp(tzOffsetMinutes, -720, 840), days, type, cancellationToken));
    }
}
