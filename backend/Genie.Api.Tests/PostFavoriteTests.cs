using Genie.Api.Data;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

public class PostFavoriteTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private static async Task<(GenieDbContext Db, BoardService Boards, PostFavoriteService Favorites, User Owner, User Other, CourseOffering Course, Guid BoardId)> Setup()
    {
        var db = TestDb.Create();
        var owner = await TestDb.CreateUserAsync(db, "owner@test.com");
        var other = await TestDb.CreateUserAsync(db, "other@test.com");
        var course = await TestDb.CreateCourseAsync(db, owner.Id, "收藏测试");
        db.Enrollments.Add(new Enrollment { UserId = other.Id, CourseOfferingId = course.Id, Status = EnrollmentStatus.Active });
        await db.SaveChangesAsync();
        var boardId = await db.CourseBoards.Where(item => item.CourseOfferingId == course.Id).Select(item => item.Id).SingleAsync();
        return (db, new BoardService(db), new PostFavoriteService(db), owner, other, course, boardId);
    }

    [Fact]
    public async Task Favorites_ArePersistentPerUserAndIndependentOfLikes()
    {
        var (db, boards, favorites, owner, other, _, boardId) = await Setup();
        await using var disposable = db;
        var post = await boards.CreatePostAsync(owner.Id, boardId, new CreatePostRequest { Title = "收藏测试", Content = "正文" }, Ct);
        Assert.True(await favorites.SetAsync(owner.Id, post.Id, true, Ct));
        Assert.True(await favorites.SetAsync(owner.Id, post.Id, true, Ct));
        Assert.Equal(1, await db.PostFavorites.CountAsync());
        db.ChangeTracker.Clear();
        var detail = await boards.GetPostAsync(owner.Id, post.Id, Ct);
        Assert.True(detail!.Post.FavoritedByMe);
        Assert.Equal(1, detail.Post.FavoriteCount);
        Assert.Equal(new FavoriteResponse(true, 1), await favorites.GetStateAsync(owner.Id, post.Id, Ct));
        Assert.Equal(new FavoriteResponse(false, 1), await favorites.GetStateAsync(other.Id, post.Id, Ct));
        Assert.False(detail.Post.LikedByMe);
        Assert.False((await boards.GetPostAsync(other.Id, post.Id, Ct))!.Post.FavoritedByMe);
        Assert.Empty((await favorites.ListAsync(other.Id, 1, 10, Ct)).Items);
        Assert.True(Assert.Single((await favorites.ListAsync(owner.Id, 1, 10, Ct)).Items).FavoritedByMe);
        Assert.True(Assert.Single((await boards.GetPostsAsync(owner.Id, boardId, null, 1, 10, Ct))!.Items).FavoritedByMe);
        Assert.True(Assert.Single((await boards.SearchPostsAsync(owner.Id, boardId, "收藏", 1, 10, Ct))!.Items).FavoritedByMe);
        await boards.ToggleLikeAsync(owner.Id, post.Id, Ct);
        await favorites.SetAsync(other.Id, post.Id, true, Ct);
        Assert.Equal(2, (await boards.GetPostAsync(owner.Id, post.Id, Ct))!.Post.FavoriteCount);
        await favorites.SetAsync(owner.Id, post.Id, false, Ct);
        await favorites.SetAsync(owner.Id, post.Id, false, Ct);
        Assert.Empty((await favorites.ListAsync(owner.Id, 1, 10, Ct)).Items);
        Assert.True((await boards.GetPostAsync(owner.Id, post.Id, Ct))!.Post.LikedByMe);
        Assert.Equal(1, (await boards.GetPostAsync(owner.Id, post.Id, Ct))!.Post.FavoriteCount);
    }

    [Fact]
    public async Task Favorites_PaginateAndDisappearAfterPostDeletionOrWithdrawal()
    {
        var (db, boards, favorites, owner, _, course, boardId) = await Setup();
        await using var disposable = db;
        for (var i = 0; i < 11; i++)
        {
            var post = await boards.CreatePostAsync(owner.Id, boardId, new CreatePostRequest { Title = $"收藏{i}", Content = "正文" }, Ct);
            await favorites.SetAsync(owner.Id, post.Id, true, Ct);
        }
        var first = await favorites.ListAsync(owner.Id, 1, 10, Ct);
        var second = await favorites.ListAsync(owner.Id, 2, 10, Ct);
        Assert.Equal(11, first.Total);
        Assert.Equal(10, first.Items.Count);
        Assert.Single(second.Items);
        Assert.Empty(first.Items.Select(item => item.Id).Intersect(second.Items.Select(item => item.Id)));
        await boards.DeletePostAsync(owner.Id, second.Items[0].Id, Ct);
        Assert.Equal(10, (await favorites.ListAsync(owner.Id, 1, 10, Ct)).Total);
        Assert.Equal(10, await db.PostFavorites.CountAsync());
        await db.Enrollments.Where(item => item.UserId == owner.Id && item.CourseOfferingId == course.Id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, EnrollmentStatus.Archived));
        Assert.Empty((await favorites.ListAsync(owner.Id, 1, 10, Ct)).Items);
    }

    [Fact]
    public async Task Favorites_RejectOutsiderAndMissingPost()
    {
        var (db, boards, favorites, owner, _, _, boardId) = await Setup();
        await using var disposable = db;
        var outsider = await TestDb.CreateUserAsync(db, "outsider@test.com");
        var post = await boards.CreatePostAsync(owner.Id, boardId, new CreatePostRequest { Title = "测试", Content = "正文" }, Ct);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => favorites.SetAsync(outsider.Id, post.Id, true, Ct));
        Assert.False(await favorites.SetAsync(owner.Id, Guid.NewGuid(), true, Ct));
        Assert.False(await favorites.SetAsync(owner.Id, Guid.NewGuid(), false, Ct));
        Assert.Empty(await db.PostFavorites.ToListAsync());
    }
}
