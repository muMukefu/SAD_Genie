using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Genie;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

public class GenieCommentFeedbackTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Theory]
    [InlineData(null, 1)]
    [InlineData(0.69, 1)]
    [InlineData(0.70, 2)]
    [InlineData(0.849, 2)]
    [InlineData(0.85, 3)]
    public async Task Feedback_UsesConfidenceThreshold_AndMakesAnswerPending(double? confidence, int threshold)
    {
        await using var db = TestDb.Create();
        var (author, course, post, answer) = await CreateAnswerAsync(db, confidence);
        var service = new GenieCommentFeedbackService(db);
        var board = new BoardService(db);

        for (var index = 1; index <= threshold; index++)
        {
            var voter = await AddMemberAsync(db, course, $"member{index}@test.com");
            Assert.True(await service.SubmitAsync(answer.Id, voter.Id, GenieNegativeFeedbackKind.Dislike, Ct));

            var state = await db.Comments.AsNoTracking().SingleAsync(comment => comment.Id == answer.Id, Ct);
            Assert.Equal(index, state.NegativeCount);
            Assert.Equal(ReviewStatus.Pending, state.ReviewStatus);
            Assert.Equal(index == threshold, state.IsHidden);
            var detail = await board.GetPostAsync(author.Id, post.Id, Ct);
            Assert.Equal(index < threshold, detail!.Comments.Any(comment => comment.Id == answer.Id));
            if (index < threshold)
            {
                var voterView = await board.GetPostAsync(voter.Id, post.Id, Ct);
                Assert.True(voterView!.Comments.Single(comment => comment.Id == answer.Id).FeedbackSubmitted);
                Assert.False(detail.Comments.Single(comment => comment.Id == answer.Id).FeedbackSubmitted);
            }
            Assert.Equal(threshold == 1 ? 1 : 0, detail.Comments.Count(comment => comment.IsGenieGuidance));
        }

        Assert.Equal(threshold, await db.GenieCommentFeedbacks.CountAsync(Ct));
        Assert.False(await db.Posts.Where(item => item.Id == post.Id).Select(item => item.HasHumanReply).SingleAsync(Ct));
    }

    [Fact]
    public async Task Feedback_DeduplicatesAcrossKinds_AndAppendsGuidanceOnce()
    {
        await using var db = TestDb.Create();
        var (author, course, post, answer) = await CreateAnswerAsync(db, 0.69);
        var other = await AddMemberAsync(db, course, "member@test.com");
        var service = new GenieCommentFeedbackService(db);

        Assert.True(await service.SubmitAsync(answer.Id, author.Id, GenieNegativeFeedbackKind.Dislike, Ct));
        Assert.True(await service.SubmitAsync(answer.Id, author.Id, GenieNegativeFeedbackKind.Report, Ct));
        Assert.True(await service.SubmitAsync(answer.Id, other.Id, GenieNegativeFeedbackKind.Report, Ct));

        var votes = await db.GenieCommentFeedbacks.AsNoTracking().ToListAsync(Ct);
        Assert.Equal(2, votes.Count);
        Assert.Equal(GenieNegativeFeedbackKind.Dislike, votes.Single(vote => vote.UserId == author.Id).Kind);
        Assert.Equal(2, await db.Comments.Where(comment => comment.Id == answer.Id)
            .Select(comment => comment.NegativeCount).SingleAsync(Ct));
        Assert.Equal(1, await db.Comments.CountAsync(comment => comment.PostId == post.Id && comment.IsGenieGuidance, Ct));
        Assert.Equal(2, await db.Posts.Where(item => item.Id == post.Id).Select(item => item.ReplyCount).SingleAsync(Ct));
    }

    [Fact]
    public async Task Feedback_RejectsNonMembersAndCommentsThatAreNotAiAnswers()
    {
        await using var db = TestDb.Create();
        var (author, _, post, answer) = await CreateAnswerAsync(db, 0.9);
        var outsider = await TestDb.CreateUserAsync(db, "outsider@test.com");
        var human = new Comment { PostId = post.Id, AuthorId = author.Id, Content = "人工回复" };
        var guidance = new Comment { PostId = post.Id, IsGenieGuidance = true, Content = "求助引导" };
        db.Comments.AddRange(human, guidance);
        await db.SaveChangesAsync(Ct);
        var service = new GenieCommentFeedbackService(db);

        Assert.False(await service.SubmitAsync(answer.Id, outsider.Id, GenieNegativeFeedbackKind.Report, Ct));
        Assert.False(await service.SubmitAsync(human.Id, author.Id, GenieNegativeFeedbackKind.Report, Ct));
        Assert.False(await service.SubmitAsync(guidance.Id, author.Id, GenieNegativeFeedbackKind.Report, Ct));
        Assert.False(await service.SubmitAsync(Guid.NewGuid(), author.Id, GenieNegativeFeedbackKind.Report, Ct));
        Assert.Empty(await db.GenieCommentFeedbacks.ToListAsync(Ct));
    }

    [Fact]
    public async Task Feedback_ConcurrentRequestsCountEachUserOnce()
    {
        var connection = $"Data Source=feedback-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
        var options = new DbContextOptionsBuilder<GenieDbContext>().UseSqlite(connection).Options;
        await using var db = new GenieDbContext(options);
        await db.Database.OpenConnectionAsync(Ct);
        await db.Database.MigrateAsync(Ct);
        var (author, course, post, answer) = await CreateAnswerAsync(db, 0.69);
        var other = await AddMemberAsync(db, course, "member@test.com");

        Task<bool> Submit(Guid voter, GenieNegativeFeedbackKind kind) => Task.Run(async () =>
        {
            await using var scope = new GenieDbContext(options);
            return await new GenieCommentFeedbackService(scope).SubmitAsync(answer.Id, voter, kind, Ct);
        });
        var results = await Task.WhenAll(Submit(author.Id, GenieNegativeFeedbackKind.Dislike),
            Submit(author.Id, GenieNegativeFeedbackKind.Report), Submit(other.Id, GenieNegativeFeedbackKind.Report));

        Assert.All(results, accepted => Assert.True(accepted));
        Assert.Equal(2, await db.GenieCommentFeedbacks.CountAsync(Ct));
        Assert.Equal(2, await db.Comments.Where(comment => comment.Id == answer.Id)
            .Select(comment => comment.NegativeCount).SingleAsync(Ct));
        Assert.Equal(1, await db.Comments.CountAsync(comment => comment.PostId == post.Id && comment.IsGenieGuidance, Ct));
    }

    private static async Task<(User Author, CourseOffering Course, Post Post, Comment Answer)> CreateAnswerAsync(
        GenieDbContext db, double? confidence)
    {
        var author = await TestDb.CreateUserAsync(db, "author@test.com");
        var course = await TestDb.CreateCourseAsync(db, author.Id, "软件工程");
        var post = new Post { BoardId = course.CourseBoard!.Id, AuthorId = author.Id, Title = "课程问题", ReplyCount = 1 };
        var answer = new Comment { Post = post, IsAIAnswer = true, Confidence = confidence, Content = "Genie 建议" };
        db.Comments.Add(answer);
        await db.SaveChangesAsync(Ct);
        return (author, course, post, answer);
    }

    private static async Task<User> AddMemberAsync(GenieDbContext db, CourseOffering course, string email)
    {
        var user = await TestDb.CreateUserAsync(db, email);
        db.Enrollments.Add(new Enrollment
        {
            CourseOfferingId = course.Id,
            UserId = user.Id,
            Status = EnrollmentStatus.Active
        });
        await db.SaveChangesAsync(Ct);
        return user;
    }
}
