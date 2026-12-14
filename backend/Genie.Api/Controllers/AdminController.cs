using Genie.Api.DTOs.Admin;
using Genie.Api.Extensions;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

/// <summary>
/// 管理员复核模块（C11 / C8）：仅管理员可访问。
/// 非管理员调用由服务层查库校验后抛 UnauthorizedAccessException，经全局中间件转 401。
/// </summary>
[ApiController]
[Authorize]
[Route("api/admin")]
public class AdminController : ControllerBase
{
    private readonly IAdminReviewService _review;

    public AdminController(IAdminReviewService review) => _review = review;

    /// <summary>
    /// 待复核 AI 回答队列（ReviewStatus=Pending），分页。
    /// </summary>
    [HttpGet("review-queue")]
    public async Task<ActionResult<ReviewQueuePageResponse>> ListReviewQueue(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        return await _review.ListPendingAsync(User.GetUserId(),
            Math.Clamp(page, 1, 10000), Math.Clamp(pageSize, 1, 50), cancellationToken);
    }

    /// <summary>
    /// 复核通过：恢复 AI 回答可见性，标记 Passed。
    /// </summary>
    [HttpPost("reviews/{commentId:guid}/pass")]
    public async Task<IActionResult> Pass(Guid commentId, CancellationToken cancellationToken)
    {
        return await _review.PassAsync(User.GetUserId(), commentId, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    /// <summary>
    /// 复核驳回：软删除 AI 回答（IsHidden + Rejected），保留负样本。
    /// </summary>
    [HttpPost("reviews/{commentId:guid}/reject")]
    public async Task<IActionResult> Reject(Guid commentId, CancellationToken cancellationToken)
    {
        return await _review.RejectAsync(User.GetUserId(), commentId, cancellationToken)
            ? NoContent()
            : NotFound();
    }
}
