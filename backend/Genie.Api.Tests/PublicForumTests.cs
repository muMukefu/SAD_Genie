using Genie.Api.Common;
using Genie.Api.Data;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Services;
using Genie.Api.Services.Genie;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Genie.Api.Tests;

public class PublicForumTests
{
    [Fact]
    public async Task NonMemberCanPublishSearchAndInteractWithoutChangingEnrollment()
    {
        await using var db = TestDb.Create();
        var service = new BoardService(db);
        var member = await TestDb.CreateUserAsync(db, "member@example.com");
        var author = await TestDb.CreateUserAsync(db, "author@example.com");
        var reader = await TestDb.CreateUserAsync(db, "reader@example.com");
        var a = await TestDb.CreateCourseAsync(db, member.Id, "语音识别");
        var b = await TestDb.CreateCourseAsync(db, member.Id, "数据结构");
        var tagged = await service.PublishAsync(author.Id, new CreatePostRequest
            { Zone = PostZone.QnA, Title = "如何复习", Content = "重点", CourseIds = [a.Id, b.Id] }, default);
        var free = await service.PublishAsync(author.Id, new CreatePostRequest
            { Title = "分享", Content = "实验总结" }, default);
        Assert.Equal(PostZone.Casual, free.Zone);
        var first = await service.FeedAsync(member.Id, null, null, null, true, 1, 1, default);
        Assert.Equal(2, first.Total);
        Assert.Equal(tagged.Id, Assert.Single(first.Items).Id);
        Assert.Equal(free.Id, (await service.FeedAsync(reader.Id, null, null, null, false, 1, 1, default)).Items[0].Id);
        var search = await service.FeedAsync(reader.Id, "语音", b.Id, PostZone.QnA, false, 1, 10, default);
        Assert.Equal(2, Assert.Single(search.Items).Tags!.Count);
        Assert.True(await GenieAgentJob.EligiblePosts(db).AnyAsync(p => p.Id == tagged.Id));
        Assert.False(await GenieAgentJob.EligiblePosts(db).AnyAsync(p => p.Id == free.Id));
        await service.CreateCommentAsync(reader.Id, tagged.Id, new CreateCommentRequest { Content = "回答" }, default);
        await service.ToggleLikeAsync(reader.Id, tagged.Id, default);
        var favorites = new PostFavoriteService(db);
        Assert.True(await favorites.SetAsync(reader.Id, tagged.Id, true, default));
        Assert.Equal(1, (await favorites.ListAsync(reader.Id, 1, 10, default)).Total);
        var detail = await service.GetPostAsync(reader.Id, tagged.Id, default);
        Assert.Single(detail!.Comments);
        Assert.True(detail.Post.LikedByMe);
        Assert.False(await service.DeletePostAsync(reader.Id, tagged.Id, default));
        Assert.False(await db.Enrollments.AnyAsync(e => e.UserId != member.Id));
        foreach (var tags in new Guid[][] { [a.Id,a.Id], [Guid.NewGuid()], [a.Id,b.Id,Guid.NewGuid(),Guid.NewGuid()] })
            await Assert.ThrowsAsync<DomainException>(() => service.PublishAsync(author.Id,
                new CreatePostRequest { Title = "无效", Content = "无效", CourseIds = tags }, default));
    }

    [Fact]
    public async Task MigrationKeepsOldDiscussionRestrictedAndOutOfPublicAnswers()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new GenieDbContext(new DbContextOptionsBuilder<GenieDbContext>().UseSqlite(connection).Options);
        await db.GetService<IMigrator>().MigrateAsync("20261215104841_PersonalSchedules");
        var user = await TestDb.LegacyUserAsync(db, "user@example.com");
        var other = await TestDb.LegacyUserAsync(db, "other@example.com", disabled: true);
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库");
        var service = new BoardService(db);
        var old = new { Id = Guid.NewGuid() };
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Posts(Id, BoardId, AuthorId, Title, Content, Zone, ReplyCount, HasHumanReply, CreatedAt, UpdatedAt)
            VALUES ({old.Id}, {course.CourseBoard!.Id}, {user.Id}, '数据库事务', '数据库事务', 0, 1, 1, '2026-01-01','2026-01-01');
            INSERT INTO Comments(Id, PostId, AuthorId, Content, IsAIAnswer, IsGenieGuidance, ReviewStatus, NegativeCount, IsHidden, CreatedAt)
            VALUES ({Guid.NewGuid()}, {old.Id}, {user.Id}, '原评论', 0, 0, 0, 0, 0, '2026-01-01');
            """);
        await db.Database.MigrateAsync();
        db.ChangeTracker.Clear();
        Assert.True((await db.Users.FindAsync(user.Id))!.AiReplyDefaultEnabled);
        var disabled = await db.Users.FindAsync(other.Id);
        Assert.False(disabled!.AiReplyDefaultEnabled);
        Assert.Equal(30, disabled.AiReplyDelayMinutes);
        var detail = await service.GetPostAsync(user.Id, old.Id, default);
        Assert.Equal(course.Id, Assert.Single(detail!.Post.Tags!).Id);
        Assert.Single(detail.Comments);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.GetPostAsync(other.Id, old.Id, default));
        var question = await service.PublishAsync(user.Id,
            new CreatePostRequest { Zone = PostZone.QnA, Title = "数据库事务", Content = "数据库事务" }, default);
        Assert.Empty(await new KeywordConceptRetriever(db).RetrieveAsync(user.Id, "数据库事务", [], 5, default, question.Id));
        Assert.Single(await new KeywordConceptRetriever(db).RetrieveAsync(other.Id, "数据库事务", [], 5, default));
        Assert.Equal(1, (await service.FeedAsync(other.Id, null, null, null, true, 1, 10, default)).Total);
    }
}
