using Genie.Api.Common;
using Genie.Api.DTOs.Boards;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

public class ModerationTests
{
    [Fact]
    public async Task LegacyPostsRequireMembershipToReportAndCannotBeRemovedDirectly()
    {
        await using var db = TestDb.Create();
        var admin = await TestDb.CreateUserAsync(db, "admin@example.test");
        admin.Role = UserRole.Admin;
        var author = await TestDb.CreateUserAsync(db, "author@example.test");
        var member = await TestDb.CreateUserAsync(db, "member@example.test");
        var course = await TestDb.CreateCourseAsync(db, author.Id, "课程");
        var post = new Post { BoardId = course.CourseBoard!.Id, AuthorId = author.Id, Title = "历史帖子", Content = "正文" };
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        var mod = new ModerationService(db);
        Task Report() => mod.ReportAsync(member.Id, post.Id, null, "问题", default);
        await Assert.ThrowsAsync<DomainException>(Report);
        await Assert.ThrowsAsync<DomainException>(() => mod.DeleteAsync(admin.Id, post.Id, null, "直接删除", default));
        db.Enrollments.Add(new Enrollment { CourseOfferingId = course.Id, UserId = member.Id, Status = EnrollmentStatus.Active });
        await db.SaveChangesAsync();
        await Report();
        var report = await db.ForumReports.SingleAsync();
        await mod.DecideAsync(admin.Id, report.Id, false, "未违规", default);
        Assert.Equal(ReportState.Dismissed, report.State);
        Assert.Equal(admin.Id, report.ResolvedBy);
        Assert.True(await db.Posts.AnyAsync(p => p.Id == post.Id));
    }

    [Fact]
    public async Task AuthorDeletionClosesOnlyAffectedReports()
    {
        await using var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, "author@example.test");
        var reader = await TestDb.CreateUserAsync(db, "reader@example.test");
        var boards = new BoardService(db);
        var mod = new ModerationService(db);
        var post = await boards.PublishAsync(author.Id, new() { Title = "帖子", Content = "正文" }, default);
        var reply = await boards.CreateCommentAsync(author.Id, post.Id, new() { Content = "回复" }, default);
        await mod.ReportAsync(reader.Id, post.Id, null, "广告", default);
        await mod.ReportAsync(reader.Id, post.Id, reply.Id, "刷屏", default);
        db.ChangeTracker.Clear();
        await boards.DeleteCommentAsync(author.Id, reply.Id, default);
        Assert.Equal(ReportState.Withdrawn, (await db.ForumReports.SingleAsync(r => r.CommentId == reply.Id)).State);
        Assert.Equal(ReportState.Pending, (await db.ForumReports.SingleAsync(r => r.CommentId == null)).State);
        Assert.True(await boards.DeletePostAsync(author.Id, post.Id, default));
        Assert.All(db.ForumReports, r => Assert.Equal(ReportState.Withdrawn, r.State));
        Assert.Empty(db.AdminActions);
    }

    [Fact]
    public async Task MutingProtectsAllPublicationRoutesAndRoleChangesRespectDatabase()
    {
        await using var db = TestDb.Create();
        var mod = new ModerationService(db);
        var boards = new BoardService(db);
        var admin = await TestDb.CreateUserAsync(db, "admin@example.test");
        var student = await TestDb.CreateUserAsync(db, "student@example.test");
        admin.Role = UserRole.Admin;
        var course = await TestDb.CreateCourseAsync(db, student.Id, "软件工程");
        var request = new CreatePostRequest { Title = "提问", Content = "正文" };
        var post = await boards.PublishAsync(student.Id, request, default);
        Task Change(User a, User u, string op) => mod.ChangeUserAsync(a.Id, u.Id, op, "原因", default);
        await Assert.ThrowsAsync<DomainException>(() => Change(student, admin, "demote"));
        await Assert.ThrowsAsync<DomainException>(() => Change(admin, admin, "demote"));
        await Change(admin, student, "mute");
        await Assert.ThrowsAsync<DomainException>(() => Change(admin, student, "promote"));
        await Assert.ThrowsAsync<DomainException>(() => boards.PublishAsync(student.Id, request, default));
        await Assert.ThrowsAsync<DomainException>(() => boards.CreatePostAsync(student.Id, course.CourseBoard!.Id, request, default));
        await Assert.ThrowsAsync<DomainException>(() => boards.CreateCommentAsync(student.Id, post.Id, new() { Content = "回复" }, default));
        Assert.NotNull(await boards.GetPostAsync(student.Id, post.Id, default));
        await Change(admin, student, "unmute");
        await boards.CreateCommentAsync(student.Id, post.Id, new() { Content = "回复" }, default);
        await Change(admin, student, "promote");
        await Change(student, admin, "demote");
        await Assert.ThrowsAsync<DomainException>(() => Change(admin, student, "demote"));
        Assert.Equal(4, await db.AdminActions.CountAsync());
    }

    [Fact]
    public async Task ReportsPreserveEvidenceDeduplicateAndCloseWhenContentDisappears()
    {
        await using var db = TestDb.Create();
        var mod = new ModerationService(db);
        var admin = await TestDb.CreateUserAsync(db, "admin@example.test");
        var a = await TestDb.CreateUserAsync(db, "a@example.test");
        var b = await TestDb.CreateUserAsync(db, "b@example.test");
        admin.Role = UserRole.Admin;
        var boards = new BoardService(db);
        var post = await boards.PublishAsync(a.Id, new() { Title = "测试", Content = "原文" }, default);
        var reply = await boards.CreateCommentAsync(a.Id, post.Id, new() { Content = "原评论" }, default);
        db.ChangeTracker.Clear();
        Task Report(Guid? comment) => mod.ReportAsync(b.Id, post.Id, comment, "广告", default);
        await Report(reply.Id);
        await Report(null);
        await Assert.ThrowsAsync<DomainException>(() => Report(reply.Id));
        await Assert.ThrowsAsync<DomainException>(() => mod.ReportAsync(a.Id, post.Id, null, "自己", default));
        await Assert.ThrowsAsync<DomainException>(() => mod.DeleteAsync(b.Id, post.Id, null, "删除", default));
        var report = await db.ForumReports.SingleAsync(r => r.CommentId != null);
        await mod.DecideAsync(admin.Id, report.Id, true, "违规评论", default);
        Assert.Equal(ReportState.Removed, report.State);
        Assert.Equal("原评论", report.Content);
        Assert.Equal(1, (await db.Posts.SingleAsync()).ReplyCount);
        Assert.True((await db.Comments.SingleAsync()).IsDeleted);
        Assert.Empty(db.ForumActivities);
        await Assert.ThrowsAsync<DomainException>(() => mod.DecideAsync(admin.Id, report.Id, false, "再次处理", default));
        await mod.DeleteAsync(admin.Id, post.Id, null, "违规内容", default);
        Assert.Empty(db.Posts);
        Assert.All(db.ForumReports, r => Assert.Equal(ReportState.Removed, r.State));
        Assert.Equal(3, await db.AdminActions.CountAsync());
    }
}
