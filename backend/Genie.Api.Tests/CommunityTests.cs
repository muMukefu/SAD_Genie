using System.Security.Claims;
using System.Text.Json;
using Genie.Api.Controllers;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

public class CommunityTests
{
    private static CommunityController As(Data.GenieDbContext db, Guid user) => new(db)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.ToString())]))
            }
        }
    };

    private static JsonElement Value(IActionResult response) =>
        JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(response).Value);

    [Fact]
    public async Task FollowIsPersonalAndChangesRecommendationWithoutEnrollment()
    {
        await using var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, "author@example.org");
        var user = await TestDb.CreateUserAsync(db, "reader@example.org");
        var course = await TestDb.CreateCourseAsync(db, author.Id, "计算机网络");
        var service = new BoardService(db);
        var api = As(db, user.Id);
        var tagged = await service.PublishAsync(author.Id, new CreatePostRequest
            { Title = "网络", Content = "讨论", CourseIds = [course.Id] }, default);
        var free = await service.PublishAsync(author.Id, new CreatePostRequest { Title = "校园", Content = "迎新" }, default);
        await db.Posts.Where(p => p.Id == tagged.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, DateTime.Now.AddHours(-2)));
        await api.Follow(course.Id, default);
        await api.Follow(course.Id, default);
        Assert.Single(await db.CourseFollows.ToListAsync());
        Assert.False(await db.Enrollments.AnyAsync(e => e.UserId == user.Id));
        Assert.Equal(0, Value(await As(db, author.Id).Summary(default)).GetProperty("followed").GetArrayLength());
        Assert.Equal(1, Value(await api.Summary(default)).GetProperty("hot").GetArrayLength());
        async Task<PostsPageResponse> Feed(string mode) =>
            await service.FeedAsync(user.Id, null, null, null, mode == "recommended", 1, 10, default, mode);
        Assert.Equal(tagged.Id, (await Feed("recommended")).Items.First().Id);
        await api.Unfollow(course.Id, default);
        Assert.Equal(free.Id, (await Feed("recommended")).Items.First().Id);
        Assert.Empty((await Feed("mine")).Items);
        Assert.IsType<ForbidResult>(await api.Highlight(tagged.Id, new(true, true), default));
        author.Role = UserRole.Admin;
        await db.SaveChangesAsync();
        await As(db, author.Id).Highlight(tagged.Id, new(true, true), default);
        Assert.True((await Feed("latest")).Items.First().IsPinned);
        Assert.True(Assert.Single((await Feed("featured")).Items).IsFeatured);
        await service.ToggleLikeAsync(user.Id, free.Id, default);
        Assert.Equal(free.Id, (await Feed("hot")).Items.First().Id);
        await db.Posts.Where(p => p.Id == free.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.CreatedAt, DateTime.Now.AddDays(-8)));
        Assert.Equal(tagged.Id, Assert.Single((await Feed("hot")).Items).Id);
    }

    [Fact]
    public async Task MessagesBelongOnlyToAuthorAndDisappearWithInteractions()
    {
        await using var db = TestDb.Create();
        var a = (await TestDb.CreateUserAsync(db, "author@example.org")).Id;
        var b = (await TestDb.CreateUserAsync(db, "reader@example.org")).Id;
        var service = new BoardService(db);
        var post = await service.PublishAsync(a, new CreatePostRequest { Title = "标题", Content = "内容" }, default);
        await service.ToggleLikeAsync(a, post.Id, default);
        await service.ToggleLikeAsync(b, post.Id, default);
        var comment = await service.CreateCommentAsync(b, post.Id, new CreateCommentRequest { Content = "评论" }, default);
        var owner = As(db, a);
        var reader = As(db, b);
        Assert.Equal(1, Value(await reader.Comments(default)).GetProperty("total").GetInt32());
        Assert.Equal(0, Value(await owner.Comments(default)).GetProperty("total").GetInt32());
        Assert.Equal(0, Value(await reader.Messages(default)).GetProperty("total").GetInt32());
        Assert.Equal(2, Value(await owner.Messages(default)).GetProperty("total").GetInt32());
        await reader.Read(default);
        async Task<int> Unread() => Value(await owner.Summary(default)).GetProperty("unread").GetInt32();
        Assert.Equal(2, await Unread());
        await owner.Read(default, (await db.ForumActivities.FirstAsync()).Id);
        Assert.Equal(1, await Unread());
        await owner.Read(default);
        Assert.Equal(0, await Unread());
        await service.ToggleLikeAsync(b, post.Id, default);
        await service.DeleteCommentAsync(b, comment.Id, default);
        Assert.Empty(await db.ForumActivities.ToListAsync());
    }
}
