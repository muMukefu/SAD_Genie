using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Genie;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 管理员复核闭环（C11 / C8）：非管理员越权拒绝；队列只含 Pending 的 AI 回答；
/// 通过恢复可见、驳回软删除；被点踩/举报的回答进入队列。
/// </summary>
public class AdminReviewTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static async Task<(GenieDbContext Db, AdminReviewService Service, User Admin, User Student,
        Comment PendingAnswer, Post Post)> SetupAsync()
    {
        var db = TestDb.Create();
        var admin = await TestDb.CreateUserAsync(db, "admin@test.com");
        admin.Role = UserRole.Admin;
        var student = await TestDb.CreateUserAsync(db, "student@test.com");
        var course = await TestDb.CreateCourseAsync(db, admin.Id, "软件工程");
        var post = new Post { BoardId = course.CourseBoard!.Id, AuthorId = admin.Id, Title = "课程问题", ReplyCount = 1 };
        var answer = new Comment
        {
            Post = post,
            IsAIAnswer = true,
            Confidence = 0.6,
            Content = "Genie 回答",
            ReviewStatus = ReviewStatus.Pending,
            NegativeCount = 2,
            IsHidden = true
        };
        db.Comments.Add(answer);
        await db.SaveChangesAsync(Ct);
        return (db, new AdminReviewService(db), admin, student, answer, post);
    }

    /// <summary>
    /// 在新帖下创建一条评论：每个帖子至多一条 AI 回答（唯一索引 IX_Comments_PostId_Genie），
    /// 所以测试用的噪声评论必须各占一个新帖。
    /// </summary>
    private static Comment AddCommentOnNewPost(GenieDbContext db, Guid boardId, Guid authorId,
        string content, ReviewStatus status, bool isAi, bool isGuidance = false, bool hidden = false)
    {
        var post = new Post { BoardId = boardId, AuthorId = authorId, Title = "noise", ReplyCount = 0 };
        db.Posts.Add(post);
        var comment = new Comment
        {
            Post = post,
            Content = content,
            ReviewStatus = status,
            IsAIAnswer = isAi,
            IsGenieGuidance = isGuidance,
            IsHidden = hidden,
            AuthorId = isAi || isGuidance ? null : authorId
        };
        db.Comments.Add(comment);
        return comment;
    }

    [Fact]
    public async Task NonAdmin_CannotAccessReviewQueue()
    {
        var (_, service, _, student, _, _) = await SetupAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.ListPendingAsync(student.Id, 1, 20, Ct));
    }

    [Fact]
    public async Task NonAdmin_CannotPassOrReject()
    {
        var (_, service, _, student, answer, _) = await SetupAsync();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.PassAsync(student.Id, answer.Id, Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.RejectAsync(student.Id, answer.Id, Ct));
    }

    [Fact]
    public async Task ListPending_ReturnsOnlyPendingAiAnswers()
    {
        var (db, service, admin, _, pending, post) = await SetupAsync();
        AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "已通过", ReviewStatus.Passed, isAi: true);
        AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "已驳回", ReviewStatus.Rejected, isAi: true, hidden: true);
        AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "未举报", ReviewStatus.None, isAi: true);
        AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "人工评论", ReviewStatus.Pending, isAi: false);
        AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "求助引导", ReviewStatus.Pending, isAi: false, isGuidance: true);
        await db.SaveChangesAsync(Ct);

        var page = await service.ListPendingAsync(admin.Id, 1, 20, Ct);

        Assert.Equal(1, page.Total);
        Assert.Single(page.Items);
        Assert.Equal(pending.Id, page.Items[0].CommentId);
        Assert.Equal("软件工程", page.Items[0].CourseName);
        Assert.Equal("课程问题", page.Items[0].PostTitle);
    }

    [Fact]
    public async Task Pass_RestoresVisibility_AndRemovesFromQueue()
    {
        var (db, service, admin, _, answer, _) = await SetupAsync();
        Assert.True(answer.IsHidden);

        Assert.True(await service.PassAsync(admin.Id, answer.Id, Ct));

        var updated = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == answer.Id, Ct);
        Assert.Equal(ReviewStatus.Passed, updated.ReviewStatus);
        Assert.False(updated.IsHidden);
        var detail = await new BoardService(db).GetPostAsync(admin.Id, answer.PostId, Ct);
        Assert.Contains(detail!.Comments, c => c.Id == answer.Id);
        Assert.Equal("通过 AI 回答", Assert.Single(db.AdminActions).Action);

        Assert.Equal(0, (await service.ListPendingAsync(admin.Id, 1, 20, Ct)).Total);
    }

    [Fact]
    public async Task Reject_SoftDeletes_AndRemovesFromQueue()
    {
        var (db, service, admin, _, answer, _) = await SetupAsync();

        Assert.True(await service.RejectAsync(admin.Id, answer.Id, Ct));

        var updated = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == answer.Id, Ct);
        Assert.Equal(ReviewStatus.Rejected, updated.ReviewStatus);
        Assert.True(updated.IsHidden);
        // 软删除：行仍保留，作为负样本（design §2.4 BR10）
        Assert.True(await db.Comments.AnyAsync(c => c.Id == answer.Id, Ct));

        Assert.Equal(0, (await service.ListPendingAsync(admin.Id, 1, 20, Ct)).Total);
    }

    [Fact]
    public async Task Pass_OnNonPendingOrMissing_ReturnsFalse()
    {
        var (db, service, admin, _, _, post) = await SetupAsync();
        var passed = AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "已通过", ReviewStatus.Passed, isAi: true);
        var human = AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "人工评论", ReviewStatus.Pending, isAi: false);
        await db.SaveChangesAsync(Ct);

        Assert.False(await service.PassAsync(admin.Id, passed.Id, Ct));
        Assert.False(await service.PassAsync(admin.Id, human.Id, Ct));
        Assert.False(await service.PassAsync(admin.Id, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task Reject_OnNonPendingOrMissing_ReturnsFalse()
    {
        var (db, service, admin, _, _, post) = await SetupAsync();
        var rejected = AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "已驳回", ReviewStatus.Rejected, isAi: true);
        var guidance = AddCommentOnNewPost(db, post.BoardId!.Value, admin.Id, "引导", ReviewStatus.Pending, isAi: false, isGuidance: true);
        await db.SaveChangesAsync(Ct);

        Assert.False(await service.RejectAsync(admin.Id, rejected.Id, Ct));
        Assert.False(await service.RejectAsync(admin.Id, guidance.Id, Ct));
        Assert.False(await service.RejectAsync(admin.Id, Guid.NewGuid(), Ct));
    }

    [Fact]
    public async Task Feedback_MakesAnswerVisibleToAdmin_ThenRejectHidesIt()
    {
        var db = TestDb.Create();
        var admin = await TestDb.CreateUserAsync(db, "admin@test.com");
        admin.Role = UserRole.Admin;
        var author = await TestDb.CreateUserAsync(db, "author@test.com");
        var course = await TestDb.CreateCourseAsync(db, author.Id, "软件工程");
        // 反馈提交要求提交者是该课程活跃选课成员
        db.Enrollments.Add(new Enrollment { CourseOfferingId = course.Id, UserId = admin.Id, Status = EnrollmentStatus.Active });
        var post = new Post { BoardId = course.CourseBoard!.Id, AuthorId = author.Id, Title = "课程问题", ReplyCount = 1 };
        var answer = new Comment { Post = post, IsAIAnswer = true, Confidence = 0.5, Content = "低置信回答" };
        db.Comments.Add(answer);
        await db.SaveChangesAsync(Ct);

        var feedback = new GenieCommentFeedbackService(db);
        Assert.True(await feedback.SubmitAsync(answer.Id, admin.Id, GenieNegativeFeedbackKind.Report, Ct));

        var service = new AdminReviewService(db);
        var page = await service.ListPendingAsync(admin.Id, 1, 20, Ct);
        Assert.Equal(1, page.Total);
        Assert.Equal(answer.Id, page.Items[0].CommentId);
        Assert.NotNull(page.Items[0].FirstFeedbackAt);

        Assert.True(await service.RejectAsync(admin.Id, answer.Id, Ct));
        Assert.Contains("未通过复核", (await db.Comments.SingleAsync(c => c.IsGenieGuidance, Ct)).Content);
        Assert.False(await feedback.SubmitAsync(answer.Id, author.Id, GenieNegativeFeedbackKind.Report, Ct));
        var updated = await db.Comments.AsNoTracking().SingleAsync(c => c.Id == answer.Id, Ct);
        Assert.Equal(ReviewStatus.Rejected, updated.ReviewStatus);
        Assert.True(updated.IsHidden);
    }

    [Fact]
    public async Task RoleIsCheckedAgainstDatabase_NotTokenClaim()
    {
        // 模拟「曾是管理员但已被降权」：DB 里是 Student，接口仍应拒绝。
        var (db, service, admin, _, answer, _) = await SetupAsync();
        admin.Role = UserRole.Student;
        await db.SaveChangesAsync(Ct);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.ListPendingAsync(admin.Id, 1, 20, Ct));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.RejectAsync(admin.Id, answer.Id, Ct));
    }
}
