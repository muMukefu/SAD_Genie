using Genie.Api.Data;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 共享课程板块：发帖/列表/评论/删除（QnA 帖子是 Genie 概念问答的语料）。
/// </summary>
public class BoardTests
{
    private static async Task<(GenieDbContext Db, BoardService Boards, User User, CourseOffering Course, Guid BoardId)>
        CreateUserWithBoardAsync(string courseName)
    {
        var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, courseName);
        var boardId = (await db.CourseBoards.SingleAsync(board => board.CourseOfferingId == course.Id)).Id;
        return (db, new BoardService(db), user, course, boardId);
    }

    private static CreatePostRequest PostRequest(string title, string content = "正文内容") => new()
    {
        Title = title, Content = content, Zone = PostZone.QnA
    };

    [Fact]
    public async Task CreatePost_AppearsInBoardList_WithAuthorNickname()
    {
        var (db, boards, user, _, boardId) = await CreateUserWithBoardAsync("数据库系统");
        await boards.CreatePostAsync(user.Id, boardId, PostRequest("如何理解依赖倒置？"), CancellationToken.None);
        await boards.CreatePostAsync(user.Id, boardId, PostRequest("第三次作业讨论"), CancellationToken.None);

        var page = await boards.GetPostsAsync(user.Id, boardId, null, 1, 20, CancellationToken.None);

        Assert.NotNull(page);
        Assert.Equal(2, page!.Total);
        Assert.Equal(2, page.Items.Count);
        Assert.All(page.Items, post => Assert.Equal(user.Nickname, post.AuthorNickname));
        Assert.All(page.Items, post => Assert.Equal(user.Id, post.AuthorId));
        Assert.Equal("第三次作业讨论", page.Items[0].Title); // 按时间倒序
    }

    [Fact]
    public async Task CreateComment_IncrementsReplyCount_AndShowsInDetail()
    {
        var (db, boards, user, _, boardId) = await CreateUserWithBoardAsync("数据库系统");
        var post = await boards.CreatePostAsync(user.Id, boardId, PostRequest("如何理解依赖倒置？"), CancellationToken.None);

        var comment = await boards.CreateCommentAsync(user.Id, post.Id,
            new CreateCommentRequest { Content = "可以结合依赖注入理解。" }, CancellationToken.None);

        Assert.Equal(user.Nickname, comment.AuthorNickname);
        Assert.Equal(user.Id, comment.AuthorId);
        var detail = await boards.GetPostAsync(user.Id, post.Id, CancellationToken.None);
        Assert.NotNull(detail);
        Assert.Equal(1, detail!.Post.ReplyCount);
        Assert.Single(detail.Comments);
        Assert.Equal(user.Id, detail.Post.AuthorId);
        Assert.Equal(user.Id, detail.Comments[0].AuthorId);
        Assert.False(detail.Comments[0].FeedbackSubmitted);
        Assert.Contains("依赖注入", detail.Comments[0].Content);

        var updated = await db.Posts.AsNoTracking().SingleAsync(item => item.Id == post.Id);
        Assert.True(updated.HasHumanReply);
    }

    [Fact]
    public async Task NotEnrolledUser_CannotViewOrPost()
    {
        var (db, boards, owner, _, boardId) = await CreateUserWithBoardAsync("数据库系统");
        var outsider = await TestDb.CreateUserAsync(db, "outsider@test.com");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            boards.GetPostsAsync(outsider.Id, boardId, null, 1, 20, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            boards.CreatePostAsync(outsider.Id, boardId, PostRequest("蹭帖"), CancellationToken.None));
    }

    [Fact]
    public async Task DeleteOwnPost_RemovesPostAndComments()
    {
        var (db, boards, user, _, boardId) = await CreateUserWithBoardAsync("数据库系统");
        var post = await boards.CreatePostAsync(user.Id, boardId, PostRequest("如何理解依赖倒置？"), CancellationToken.None);
        await boards.CreateCommentAsync(user.Id, post.Id,
            new CreateCommentRequest { Content = "回复" }, CancellationToken.None);

        Assert.True(await boards.DeletePostAsync(user.Id, post.Id, CancellationToken.None));
        Assert.Null(await boards.GetPostAsync(user.Id, post.Id, CancellationToken.None));
        Assert.Empty(await db.Comments.Where(comment => comment.PostId == post.Id).ToListAsync());
    }

    [Fact]
    public async Task DeleteOthersPost_ReturnsFalse()
    {
        var (db, boards, owner, _, boardId) = await CreateUserWithBoardAsync("数据库系统");
        var post = await boards.CreatePostAsync(owner.Id, boardId, PostRequest("如何理解依赖倒置？"), CancellationToken.None);
        var other = await TestDb.CreateUserAsync(db, "other@test.com");

        Assert.False(await boards.DeletePostAsync(other.Id, post.Id, CancellationToken.None));
        Assert.NotNull(await boards.GetPostAsync(owner.Id, post.Id, CancellationToken.None));
    }
    [Fact]
    public async Task SearchPosts_FiltersZoneBeforeCountingAndPaging()
    {
        var (db, boards, user, _, boardId) = await CreateUserWithBoardAsync("分区搜索");
        await using var disposable = db;
        for (var i = 0; i < 11; i++)
            await boards.CreatePostAsync(user.Id, boardId, PostRequest($"事务问答{i}"), CancellationToken.None);
        await boards.CreatePostAsync(user.Id, boardId,
            new CreatePostRequest { Title = "事务闲聊", Content = "测试", Zone = PostZone.Casual }, CancellationToken.None);
        var first = await boards.SearchPostsAsync(user.Id, boardId, "事务", 1, 10, CancellationToken.None, PostZone.QnA);
        var second = await boards.SearchPostsAsync(user.Id, boardId, "事务", 2, 10, CancellationToken.None, PostZone.QnA);
        var casual = await boards.SearchPostsAsync(user.Id, boardId, "事务", 1, 10, CancellationToken.None, PostZone.Casual);
        Assert.Equal(11, first!.Total);
        Assert.Equal(10, first.Items.Count);
        Assert.Single(second!.Items);
        Assert.All(first.Items.Concat(second.Items), post => Assert.Equal(PostZone.QnA, post.Zone));
        Assert.Equal(1, casual!.Total);
        Assert.Equal(PostZone.Casual, Assert.Single(casual.Items).Zone);
    }

}
