using System.Security.Claims;
using System.Text.Json;
using Genie.Api.Controllers;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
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
        Assert.Equal(0, Value(await reader.Comments(default)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task MigrationKeepsLegacyInboxAndRollbackDropsOnlyExtraCopies()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new Data.GenieDbContext(new DbContextOptionsBuilder<Data.GenieDbContext>()
            .UseSqlite(connection).Options);
        const string previous = "20261224134620_AddCommentThreading";
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync();
        var owner = (await TestDb.CreateUserAsync(db, "owner@example.org")).Id;
        var reader = (await TestDb.CreateUserAsync(db, "reader@example.org")).Id;
        var boards = new BoardService(db);
        var post = await boards.PublishAsync(owner, new() { Title = "旧帖", Content = "内容" }, default);
        // 业务实体仅适用于最新结构。先准备数据，再回退到旧版消息表。
        db.ChangeTracker.Clear();
        await migrator.MigrateAsync(previous);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ForumActivities(Id, ActorId, PostId, CreatedAt)
            VALUES ({Guid.NewGuid()}, {reader}, {post.Id}, {DateTime.UtcNow})
            """);
        await migrator.MigrateAsync();
        async Task<int> Total(Guid user) => Value(await As(db, user).Messages(default)).GetProperty("total").GetInt32();
        Assert.Equal(1, await Total(owner));
        Assert.Equal(0, await Total(reader));
        var root = await boards.CreateCommentAsync(reader, post.Id, new() { Content = "问题" }, default);
        await boards.CreateCommentAsync(owner, post.Id, new() { Content = "答案", ParentCommentId = root.Id }, default);
        Assert.Equal(1, await Total(reader));
        await migrator.MigrateAsync(previous);
        await migrator.MigrateAsync();
        Assert.Equal(2, await Total(owner));
        Assert.Equal(0, await Total(reader));
        Assert.Equal(2, await db.Comments.CountAsync());
    }

    [Fact]
    public async Task ThreadRecipientsHaveIndependentInboxesAndReadState()
    {
        await using var db = TestDb.Create();
        var a = (await TestDb.CreateUserAsync(db, "owner@example.org")).Id;
        var b = (await TestDb.CreateUserAsync(db, "commenter@example.org")).Id;
        var c = (await TestDb.CreateUserAsync(db, "reader@example.org")).Id;
        var boards = new BoardService(db);
        var post = await boards.PublishAsync(a, new() { Title = "讨论", Content = "正文" }, default);
        var root = await boards.CreateCommentAsync(b, post.Id, new() { Content = "问题" }, default);
        await As(db, a).Read(default);
        var reply = await boards.CreateCommentAsync(c, post.Id, new() { Content = "回复", ParentCommentId = root.Id }, default);
        async Task<int> Unread(Guid id) => Value(await As(db, id).Summary(default)).GetProperty("unread").GetInt32();
        Assert.Equal(1, await Unread(a));
        Assert.Equal(1, await Unread(b));
        Assert.Equal(0, await Unread(c));
        var message = Value(await As(db, b).Messages(default)).GetProperty("items")[0];
        Assert.Equal(reply.Id, message.GetProperty("CommentId").GetGuid());
        var id = message.GetProperty("Id").GetGuid();
        await As(db, a).Read(default, id);
        Assert.Equal(1, await Unread(b));
        await As(db, b).Read(default, id);
        Assert.Equal(0, await Unread(b));
        Assert.Equal(1, await Unread(a));

        // 帖主回复二级评论，只通知直接目标。
        var response = await boards.CreateCommentAsync(a, post.Id, new() { Content = "再回复", ParentCommentId = reply.Id }, default);
        Assert.Equal(c, (await db.ForumActivities.SingleAsync(m => m.CommentId == response.Id)).RecipientId);
        var toOwner = await boards.CreateCommentAsync(b, post.Id, new() { Content = "谢谢", ParentCommentId = response.Id }, default);
        Assert.Equal(a, (await db.ForumActivities.SingleAsync(m => m.CommentId == toOwner.Id)).RecipientId);
        var self = await boards.CreateCommentAsync(b, post.Id, new() { Content = "补充", ParentCommentId = root.Id }, default);
        Assert.Equal(a, (await db.ForumActivities.SingleAsync(m => m.CommentId == self.Id)).RecipientId);
        await boards.DeleteCommentAsync(c, reply.Id, default);
        Assert.False(await db.ForumActivities.AnyAsync(m => m.CommentId == reply.Id));
        Assert.Equal(0, Value(await As(db, b).Messages(default)).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task AdminRemovalPreservesThreadButRemovesBodyFromListsAndInbox()
    {
        await using var db = TestDb.Create();
        var admin = await TestDb.CreateUserAsync(db, "admin@example.org");
        admin.Role = UserRole.Admin;
        var user = await TestDb.CreateUserAsync(db, "user@example.org");
        var boards = new BoardService(db);
        var mod = new ModerationService(db);
        var post = await boards.PublishAsync(admin.Id, new() { Title = "帖子", Content = "正文" }, default);
        var root = await boards.CreateCommentAsync(user.Id, post.Id, new() { Content = "删除原文" }, default);
        var child = await boards.CreateCommentAsync(admin.Id, post.Id, new() { Content = "保留", ParentCommentId = root.Id }, default);
        await mod.DeleteAsync(admin.Id, post.Id, root.Id, "违规", default);
        db.ChangeTracker.Clear();
        var detail = (await boards.GetPostAsync(user.Id, post.Id, default))!;
        Assert.Equal(2, detail.Post.ReplyCount);
        Assert.Equal("该评论已删除", detail.Comments.Single(c => c.Id == root.Id).Content);
        Assert.Equal(root.Id, detail.Comments.Single(c => c.Id == child.Id).ParentCommentId);
        Assert.Equal(0, Value(await As(db, user.Id).Comments(default)).GetProperty("total").GetInt32());
        Assert.Equal(0, Value(await As(db, admin.Id).Messages(default)).GetProperty("total").GetInt32());
        Assert.Equal(1, Value(await As(db, user.Id).Messages(default)).GetProperty("total").GetInt32());
        var management = new ManagementController(db, mod) { ControllerContext = As(db, admin.Id).ControllerContext };
        Assert.Equal(0, Value(await management.ContentList("删除原文", default, true)).GetProperty("total").GetInt32());
        Assert.Equal(1, Value(await management.Overview(default)).GetProperty("comments").GetInt32());
        Assert.Single(db.AdminActions);
        await Assert.ThrowsAsync<Common.DomainException>(() => mod.ReportAsync(admin.Id, post.Id, root.Id, "举报", default));
        var next = await boards.CreateCommentAsync(user.Id, post.Id, new() { Content = "继续", ParentCommentId = child.Id }, default);
        Assert.Equal(root.Id, next.ParentCommentId);
    }
}
