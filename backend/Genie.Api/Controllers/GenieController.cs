using System.ComponentModel.DataAnnotations;
using Genie.Api.Data;
using Genie.Api.DTOs.Genie;
using Genie.Api.Extensions;
using Genie.Api.Services.Genie;
using Hangfire;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/genie")]
public class GenieController : ControllerBase
{
    private readonly IGenieQueryService _genieQueryService;

    public GenieController(IGenieQueryService genieQueryService) => _genieQueryService = genieQueryService;

    [HttpGet("stats")]
    public Task<GenieAgentStatsResponse> Stats([FromServices] GenieAgentStatsService stats,
        [FromQuery, Range(1, 30)] int days = 30, CancellationToken cancellationToken = default)
        => stats.GetAsync(days, cancellationToken);

    [HttpGet("settings/exam-week")]
    public async Task<ActionResult<GenieExamWeekSettings>> GetExamWeek([FromServices] GenieDbContext db,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var setting = await db.Users.Where(user => user.Id == userId)
            .Select(user => new GenieExamWeekSettings { IsExamWeek = user.IsExamWeek })
            .SingleOrDefaultAsync(cancellationToken);
        return setting is null ? NotFound() : Ok(setting);
    }

    [HttpPut("settings/exam-week")]
    public async Task<IActionResult> SetExamWeek(GenieExamWeekSettings request, [FromServices] GenieDbContext db,
        CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        var now = DateTimeOffset.UtcNow;
        var updated = await db.Users.Where(user => user.Id == userId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.IsExamWeek, request.IsExamWeek == true)
                .SetProperty(user => user.UpdatedAt, now), cancellationToken);
        return updated == 0 ? NotFound() : NoContent();
    }

    /// <summary>发帖者可立即请求 Genie 处理本人的待回答问答帖。</summary>
    [HttpPost("trigger/{postId:guid}")]
    public async Task<IActionResult> Trigger(Guid postId, [FromServices] GenieAgentJob agent,
        [FromServices] IBackgroundJobClient jobs, CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        if (Request.ContentLength > 0 || Request.Headers.ContainsKey("Transfer-Encoding") || Request.Query.ContainsKey("prompt"))
            return BadRequest(new { detail = "触发接口只接受帖子 ID。" });
        var state = await agent.GetTriggerStateAsync(postId, userId, cancellationToken);
        if (state == GenieTriggerState.NotFound)
            return NotFound();
        if (state == GenieTriggerState.Ineligible)
            return Conflict(new ProblemDetails { Detail = "此帖子当前不符合 Genie 回答条件。" });

        if (state == GenieTriggerState.QuotaExceeded)
            return Conflict(new ProblemDetails { Detail = "今日 AI 配额已用完，自动回复将使用本地抽取。" });
        if (await agent.CurrentPlanAsync(postId, cancellationToken) is not Guid planId) return Conflict();
        var jobId = jobs.Enqueue<GenieAgentJob>(job => job.RunAsync(postId, planId, CancellationToken.None));
        return AcceptedAtAction(nameof(PostsController.GetPost), "Posts", new { postId }, new { postId, jobId });
    }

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

    [HttpPost("comments/{id:guid}/feedback")]
    public async Task<IActionResult> CommentFeedback(Guid id, GenieCommentFeedbackRequest request,
        [FromServices] GenieCommentFeedbackService feedbackService, [FromServices] IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        // 旧客户端提交反馈也不能再触发新的系统引导。
        if (!GenieAgentJob.IsEnabled(configuration)) return NotFound();
        if (request.Kind is not { } kind)
            return BadRequest();

        return await feedbackService.SubmitAsync(id, User.GetUserId(), kind, cancellationToken)
            ? NoContent()
            : NotFound();
    }
}
