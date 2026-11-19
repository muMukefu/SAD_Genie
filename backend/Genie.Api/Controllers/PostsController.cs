using Genie.Api.DTOs.Boards;
using Genie.Api.Extensions;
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
}
