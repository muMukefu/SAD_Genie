using Genie.Api.Common;
using Genie.Api.Data;
using Genie.Api.DTOs.Boards;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 楼中楼：最多两层、回复归一化、跨帖校验与软删保留子回复。
/// </summary>
public class CommentThreadingTests
{
    private static async Task<(GenieDbContext Db, BoardService Boards, User Author, User Reader, Guid PostId)>
        CreatePostAsync()
    {
        var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, $"author-{Guid.NewGuid():N}@test.com");
        var reader = await TestDb.CreateUserAsync(db, $"reader-{Guid.NewGuid():N}@test.com");
        var boards = new BoardService(db);
        var post = await boards.PublishAsync(author.Id,
            new CreatePostRequest { Title = "楼中楼测试", Content = "正文" }, CancellationToken.None);
        return (db, boards, author, reader, post.Id);
    }

    [Fact]
    public async Task Replies_NormalizeToTwoLevels()
    {
        var (db, boards, author, reader, postId) = await CreatePostAsync();
        await using var database = db;

        var root = await boards.CreateCommentAsync(author.Id, postId,
            new CreateCommentRequest { Content = "根评论" }, CancellationToken.None);
        var reply = await boards.CreateCommentAsync(reader.Id, postId,
            new CreateCommentRequest { Content = "回复根评论", ParentCommentId = root.Id }, CancellationToken.None);
        var nested = await boards.CreateCommentAsync(author.Id, postId,
            new CreateCommentRequest { Content = "回复楼中楼", ParentCommentId = reply.Id }, CancellationToken.None);

        Assert.Null(root.ParentCommentId);
        Assert.Null(root.ReplyToCommentId);
        Assert.Null(root.ReplyToNickname);

        Assert.Equal(root.Id, reply.ParentCommentId);
        Assert.Equal(root.Id, reply.ReplyToCommentId);
        Assert.Equal(author.Nickname, reply.ReplyToNickname);

        Assert.Equal(root.Id, nested.ParentCommentId);
        Assert.Equal(reply.Id, nested.ReplyToCommentId);
        Assert.Equal(reader.Nickname, nested.ReplyToNickname);

        var detail = await boards.GetPostAsync(author.Id, postId, CancellationToken.None);
        Assert.NotNull(detail);
        Assert.Equal(3, detail!.Comments.Count);
        Assert.Equal(3, detail.Post.ReplyCount);
        Assert.Equal(root.Id, detail.Comments.Single(comment => comment.Content == "回复楼中楼").ParentCommentId);
    }

    [Fact]
    public async Task ParentFromAnotherPost_IsRejected()
    {
        var (db, boards, author, _, postId) = await CreatePostAsync();
        await using var database = db;
        var another = await boards.PublishAsync(author.Id,
            new CreatePostRequest { Title = "另一个帖子", Content = "正文" }, CancellationToken.None);
        var parent = await boards.CreateCommentAsync(author.Id, postId,
            new CreateCommentRequest { Content = "原帖评论" }, CancellationToken.None);

        var error = await Assert.ThrowsAsync<DomainException>(() => boards.CreateCommentAsync(author.Id,
            another.Id, new CreateCommentRequest { Content = "跨帖回复", ParentCommentId = parent.Id },
            CancellationToken.None));
        Assert.Equal(400, error.Status);
    }

    [Fact]
    public async Task DeleteRoot_KeepsRepliesAndMarksPlaceholder()
    {
        var (db, boards, author, reader, postId) = await CreatePostAsync();
        await using var database = db;
        var root = await boards.CreateCommentAsync(author.Id, postId,
            new CreateCommentRequest { Content = "会被删除的根评论" }, CancellationToken.None);
        await boards.CreateCommentAsync(reader.Id, postId,
            new CreateCommentRequest { Content = "仍然保留的回复", ParentCommentId = root.Id }, CancellationToken.None);

        var result = await boards.DeleteCommentAsync(author.Id, root.Id, CancellationToken.None);
        Assert.Equal(DeleteCommentResult.Deleted, result);

        var detail = await boards.GetPostAsync(author.Id, postId, CancellationToken.None);
        Assert.NotNull(detail);
        var deleted = detail!.Comments.Single(comment => comment.Id == root.Id);
        Assert.True(deleted.IsDeleted);
        Assert.Equal("该评论已删除", deleted.Content);
        Assert.Contains(detail.Comments, comment => comment.Content == "仍然保留的回复");
        Assert.Equal(2, detail.Post.ReplyCount);
        Assert.Equal(2, await db.Comments.CountAsync());
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("hidden")]
    [InlineData("negative")]
    [InlineData("ai")]
    [InlineData("guidance")]
    public async Task InactiveTargetsCannotReceiveReplies(string status)
    {
        var (db, boards, author, reader, postId) = await CreatePostAsync();
        await using var database = db;
        var root = await boards.CreateCommentAsync(author.Id, postId, new() { Content = "根评论" }, default);
        var target = await db.Comments.SingleAsync();
        target.IsDeleted = status == "deleted";
        target.IsHidden = status == "hidden";
        target.NegativeCount = status == "negative" ? 2 : 0;
        target.IsAIAnswer = status == "ai";
        target.IsGenieGuidance = status == "guidance";
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<DomainException>(() => boards.CreateCommentAsync(reader.Id, postId,
            new() { Content = "回复", ParentCommentId = root.Id }, default));
        Assert.Equal(400, error.Status);
        Assert.Equal(1, (await db.Posts.SingleAsync()).ReplyCount);
        Assert.Single(db.Comments);
        Assert.Empty(db.ForumActivities);
    }

    [Fact]
    public async Task DeleteOtherUsersComment_IsForbidden()
    {
        var (db, boards, author, reader, postId) = await CreatePostAsync();
        await using var database = db;
        var root = await boards.CreateCommentAsync(author.Id, postId,
            new CreateCommentRequest { Content = "作者的评论" }, CancellationToken.None);

        var result = await boards.DeleteCommentAsync(reader.Id, root.Id, CancellationToken.None);
        Assert.Equal(DeleteCommentResult.Forbidden, result);
        Assert.False((await db.Comments.AsNoTracking().SingleAsync(comment => comment.Id == root.Id)).IsDeleted);
    }
}
