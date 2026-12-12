using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Extensions;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/boards")]
public class BoardsController : ControllerBase
{
    private readonly IBoardService _boardService;

    public BoardsController(IBoardService boardService) => _boardService = boardService;

    /// <summary>
    /// 我加入的课程板块列表（从选课关系 Enrollment 推导）。
    /// </summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BoardSummaryResponse>>> GetMyBoards(
        CancellationToken cancellationToken)
    {
        var boards = await _boardService.GetMyBoardsAsync(User.GetUserId(), cancellationToken);
        return Ok(boards);
    }

    /// <summary>
    /// 板块帖子列表（分页，可按分区过滤）。
    /// </summary>
    [HttpGet("{boardId:guid}/posts")]
    public async Task<ActionResult<PostsPageResponse>> GetPosts(Guid boardId, [FromQuery] PostZone? zone,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken cancellationToken = default)
    {
        var result = await _boardService.GetPostsAsync(User.GetUserId(), boardId, zone,
            Math.Clamp(page, 1, 10000), Math.Clamp(pageSize, 1, 50), cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 发帖（QnA 分区帖子将作为 Genie 概念问答的检索语料）。
    /// </summary>
    [HttpPost("{boardId:guid}/posts")]
    public async Task<ActionResult<PostResponse>> CreatePost(Guid boardId, CreatePostRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var post = await _boardService.CreatePostAsync(User.GetUserId(), boardId, request, cancellationToken);
            return CreatedAtAction(nameof(PostsController.GetPost), "Posts", new { postId = post.Id }, post);
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }
}
