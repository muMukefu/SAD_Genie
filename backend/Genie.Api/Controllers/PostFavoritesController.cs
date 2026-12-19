using Genie.Api.DTOs.Boards;
using Genie.Api.Extensions;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/posts")]
public sealed class PostFavoritesController(PostFavoriteService favorites) : ControllerBase
{
    [HttpGet("favorites")]
    public Task<PostsPageResponse> List([FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default) =>
        favorites.ListAsync(User.GetUserId(), Math.Clamp(page, 1, 10000), Math.Clamp(pageSize, 1, 50), cancellationToken);

    [HttpGet("liked")]
    public Task<PostsPageResponse> Liked([FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default) =>
        favorites.ListLikedAsync(User.GetUserId(), Math.Clamp(page, 1, 10000), Math.Clamp(pageSize, 1, 50), cancellationToken);

    [HttpPut("{postId:guid}/favorite")]
    public async Task<ActionResult<FavoriteResponse>> Add(Guid postId, CancellationToken cancellationToken)
    {
        if (!await favorites.SetAsync(User.GetUserId(), postId, true, cancellationToken)) return NotFound();
        return await favorites.GetStateAsync(User.GetUserId(), postId, cancellationToken);
    }

    [HttpDelete("{postId:guid}/favorite")]
    public async Task<ActionResult<FavoriteResponse>> Remove(Guid postId, CancellationToken cancellationToken)
    {
        if (!await favorites.SetAsync(User.GetUserId(), postId, false, cancellationToken)) return NotFound();
        return await favorites.GetStateAsync(User.GetUserId(), postId, cancellationToken);
    }
}
