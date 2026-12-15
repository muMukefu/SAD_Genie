using Genie.Api.DTOs.Boards;
using Genie.Api.Extensions;
using Genie.Api.Enums;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/posts")]
public class PostsController : ControllerBase
{
    private readonly IBoardService _boardService;

    public PostsController(IBoardService boardService) => _boardService = boardService;

    [HttpGet("{postId:guid}")]
    public async Task<ActionResult<PostDetailResponse>> GetPost(Guid postId, CancellationToken cancellationToken)
    {
        var post = await _boardService.GetPostAsync(User.GetUserId(), postId, cancellationToken);
        return post is null ? NotFound() : Ok(post);
    }

    [HttpPost("{postId:guid}/comments")]
    public async Task<ActionResult<CommentResponse>> CreateComment(Guid postId, CreateCommentRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var comment = await _boardService.CreateCommentAsync(User.GetUserId(), postId, request, cancellationToken);
            return CreatedAtAction(nameof(GetPost), new { postId }, comment);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpDelete("{postId:guid}")]
    public async Task<IActionResult> DeletePost(Guid postId, CancellationToken cancellationToken)
    {
        return await _boardService.DeletePostAsync(User.GetUserId(), postId, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    [HttpGet("/api/course-tags")]
    public Task<List<CourseTagResponse>> Tags([FromQuery] string? search, CancellationToken ct)
        => _boardService.TagsAsync(search, ct);

    [HttpPost]
    public async Task<ActionResult<PostResponse>> Publish(CreatePostRequest request, CancellationToken ct)
    {
        var post = await _boardService.PublishAsync(User.GetUserId(), request, ct);
        return CreatedAtAction(nameof(GetPost), new { postId = post.Id }, post);
    }

    [HttpGet]
    public async Task<ActionResult<PostsPageResponse>> SearchPosts([FromQuery] Guid? boardId,
        [FromQuery] Guid? courseId, [FromQuery] string? sort,
        [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] PostZone? zone = null,
        CancellationToken cancellationToken = default)
    {
        if (!boardId.HasValue)
            return Ok(await _boardService.FeedAsync(User.GetUserId(), search, courseId, zone,
                sort == "recommended", Math.Clamp(page, 1, 10000), Math.Clamp(pageSize, 1, 50), cancellationToken, sort));
        var result = await _boardService.SearchPostsAsync(User.GetUserId(), boardId.Value, search,
            Math.Clamp(page, 1, 10000), Math.Clamp(pageSize, 1, 50), cancellationToken, zone);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 点赞 / 取消点赞（幂等 toggle），返回当前是否已赞与最新点赞数。
    /// </summary>
    [HttpPost("{postId:guid}/like")]
    public async Task<ActionResult<LikeResponse>> ToggleLike(Guid postId, CancellationToken cancellationToken)
    {
        try
        {
            return await _boardService.ToggleLikeAsync(User.GetUserId(), postId, cancellationToken);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    /// <summary>
    /// 删除评论：仅作者本人可删（本期无管理员角色）；AI 回答不允许物理删除。
    /// </summary>
    [HttpDelete("comments/{commentId:guid}")]
    public async Task<IActionResult> DeleteComment(Guid commentId, CancellationToken cancellationToken)
    {
        var result = await _boardService.DeleteCommentAsync(User.GetUserId(), commentId, cancellationToken);
        return result switch
        {
            DeleteCommentResult.NotFound => NotFound(),
            DeleteCommentResult.Forbidden => StatusCode(StatusCodes.Status403Forbidden),
            _ => NoContent()
        };
    }
}
