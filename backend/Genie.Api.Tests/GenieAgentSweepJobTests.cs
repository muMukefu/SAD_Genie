using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Genie;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Xunit;

namespace Genie.Api.Tests;

public class GenieAgentSweepJobTests
{
    private static readonly Microsoft.Extensions.Configuration.IConfiguration Enabled =
        GenieTestFactory.Configuration(new() { ["Genie:Agent:Enabled"] = "true" });
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 2, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo CampusZone =
        TimeZoneInfo.CreateCustomTimeZone("Campus", TimeSpan.FromHours(8), "Campus", "Campus");

    [Theory]
    [InlineData(120, 119, false, false)]
    [InlineData(120, 120, false, true)]
    [InlineData(0, 0, true, true)]
    [InlineData(1, 1, true, true)]
    [InlineData(120, 15, true, true)]
    public async Task Sweep_RespectsCustomUpperBound(int delay, int age, bool exam, bool due)
    {
        await using var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, "delay@test.com");
        author.AiReplyDelayMinutes = delay;
        author.IsExamWeek = exam;
        var course = await TestDb.CreateCourseAsync(db, author.Id, "课程");
        AddPost(db, author, course, age);
        await db.SaveChangesAsync();
        var jobs = new RecordingJobClient();
        await new GenieAgentSweepJob(db, jobs, new FixedClock(), Enabled).SweepAsync(default);
        Assert.Equal(due, jobs.PostIds.Count == 1);
    }

    [Theory]
    [InlineData(30, false, null, true)]
    [InlineData(29, false, null, false)]
    [InlineData(15, true, null, true)]
    [InlineData(14, true, null, false)]
    [InlineData(15, false, TodoPriority.Medium, true)]
    [InlineData(14, false, TodoPriority.Medium, false)]
    [InlineData(10, true, TodoPriority.High, true)]
    [InlineData(9, false, TodoPriority.High, false)]
    public async Task Sweep_UsesTheApplicableWaitingTime(int ageMinutes, bool examWeek,
        TodoPriority? priority, bool expected)
    {
        await using var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, "author@test.com");
        author.IsExamWeek = examWeek;
        var course = await TestDb.CreateCourseAsync(db, author.Id, "软件工程");
        var post = AddPost(db, author, course, ageMinutes);
        if (priority.HasValue)
            AddTodo(db, author, priority.Value);

        await db.SaveChangesAsync();
        var jobs = new RecordingJobClient();
        await new GenieAgentSweepJob(db, jobs, new FixedClock(), Enabled).SweepAsync(CancellationToken.None);

        Assert.Equal(expected ? new[] { post.Id } : Array.Empty<Guid>(), jobs.PostIds);
    }

    [Fact]
    public async Task Sweep_OnlyConsidersPublishedUpcomingTodosBelongingToTheAuthor()
    {
        await using var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, "author@test.com");
        var other = await TestDb.CreateUserAsync(db, "other@test.com");
        var course = await TestDb.CreateCourseAsync(db, author.Id, "软件工程");
        var otherCourse = await TestDb.CreateCourseAsync(db, other.Id, "操作系统");
        var post = AddPost(db, author, course, 10);

        AddTodo(db, other, TodoPriority.High);
        AddTodo(db, other, TodoPriority.High, otherCourse);
        AddTodo(db, author, TodoPriority.High, at: Now.AddMinutes(-1));
        AddTodo(db, author, TodoPriority.High, at: Now.AddHours(24).AddSeconds(1));
        AddTodo(db, author, TodoPriority.High, status: TodoStatus.Completed);
        AddTodo(db, author, TodoPriority.High, status: TodoStatus.Cancelled);
        await db.SaveChangesAsync();

        var jobs = new RecordingJobClient();
        var sweep = new GenieAgentSweepJob(db, jobs, new FixedClock(), Enabled);
        await sweep.SweepAsync(CancellationToken.None);
        Assert.Empty(jobs.PostIds);

        AddTodo(db, other, TodoPriority.High, course, Now.AddHours(24).ToOffset(TimeSpan.FromHours(8)));
        await db.SaveChangesAsync();
        await sweep.SweepAsync(CancellationToken.None);
        Assert.Equal(new[] { post.Id }, jobs.PostIds);
    }

    [Fact]
    public async Task Sweep_EnqueuesAtMostTenDuePostsOldestFirstAndProcessesTheRestOnTheNextSweep()
    {
        await using var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, "author@test.com");
        var examAuthor = await TestDb.CreateUserAsync(db, "exam-author@test.com");
        examAuthor.IsExamWeek = true;
        var course = await TestDb.CreateCourseAsync(db, author.Id, "软件工程");
        var examCourse = await TestDb.CreateCourseAsync(db, examAuthor.Id, "操作系统");

        var examPosts = Enumerable.Range(15, 6).Select(age => AddPost(db, examAuthor, examCourse, age)).ToArray();
        AddPost(db, author, course, 29);
        var regularPosts = Enumerable.Range(30, 6).Select(age => AddPost(db, author, course, age)).ToArray();
        var dueByAge = regularPosts.Reverse().Concat(examPosts.Reverse()).ToArray();
        await db.SaveChangesAsync();

        var jobs = new RecordingJobClient();
        var sweep = new GenieAgentSweepJob(db, jobs, new FixedClock(), Enabled);
        await sweep.SweepAsync(CancellationToken.None);

        var firstBatch = dueByAge.Take(10).ToArray();
        Assert.Equal(firstBatch.Select(post => post.Id), jobs.PostIds);

        // 模拟第一批已写回引导评论，下一轮只应处理剩余的到期帖。
        db.Comments.AddRange(firstBatch.Select(post => new Comment
        {
            PostId = post.Id,
            IsGenieGuidance = true,
            Content = "求助引导"
        }));
        await db.SaveChangesAsync();
        jobs.PostIds.Clear();
        await sweep.SweepAsync(CancellationToken.None);

        Assert.Equal(dueByAge.Skip(10).Select(post => post.Id), jobs.PostIds);
    }

    [Fact]
    public async Task Sweep_ExcludesIneligibleAndPreviouslyProcessedPosts()
    {
        await using var db = TestDb.Create();
        var author = await TestDb.CreateUserAsync(db, "author@test.com");
        var optedOut = await TestDb.CreateUserAsync(db, "opted-out@test.com");
        optedOut.AIDisabled = true;
        var course = await TestDb.CreateCourseAsync(db, author.Id, "软件工程");
        var otherCourse = await TestDb.CreateCourseAsync(db, optedOut.Id, "操作系统");

        var eligible = AddPost(db, author, course, 30);
        AddPost(db, author, course, 30).Zone = PostZone.Casual;
        AddPost(db, author, course, 30).HasHumanReply = true;
        var processed = AddPost(db, author, course, 30);
        db.Comments.Add(new Comment { Post = processed, IsGenieGuidance = true, Content = "求助引导" });
        AddPost(db, optedOut, otherCourse, 30);
        AddPost(db, author, otherCourse, 30); // 作者未加入课程
        await db.SaveChangesAsync();

        var jobs = new RecordingJobClient();
        await new GenieAgentSweepJob(db, jobs, new FixedClock(), Enabled).SweepAsync(CancellationToken.None);

        Assert.Equal(new[] { eligible.Id }, jobs.PostIds);
    }

    private static Post AddPost(GenieDbContext db, User author, CourseOffering course, int ageMinutes)
    {
        var post = new Post
        {
            AuthorId = author.Id,
            BoardId = course.CourseBoard!.Id,
            Title = "课程问题",
            CreatedAt = TimeZoneInfo.ConvertTime(Now, CampusZone).DateTime.AddMinutes(-ageMinutes)
        };
        db.Posts.Add(post);
        return post;
    }

    private static void AddTodo(GenieDbContext db, User user, TodoPriority priority,
        CourseOffering? course = null, DateTimeOffset? at = null, TodoStatus status = TodoStatus.Published)
    {
        db.Todos.Add(new Todo
        {
            Title = "临近考试",
            Type = TodoType.Exam,
            Scope = course is null ? EventScope.Personal : EventScope.Course,
            OwnerUserId = course is null ? user.Id : null,
            CreatedByUserId = user.Id,
            CourseOfferingId = course?.Id,
            StartTime = at ?? Now.AddHours(1),
            Priority = priority,
            Status = status
        });
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => CampusZone;
    }

    private sealed class RecordingJobClient : IBackgroundJobClient
    {
        public List<Guid> PostIds { get; } = new();

        public string Create(Job job, IState state)
        {
            Assert.Equal(typeof(GenieAgentJob), job.Type);
            Assert.Equal(nameof(GenieAgentJob.RunAsync), job.Method.Name);
            PostIds.Add(Assert.IsType<Guid>(job.Args[0]));
            return PostIds.Count.ToString();
        }

        public bool ChangeState(string jobId, IState state, string expectedState) => throw new NotSupportedException();
    }
}
