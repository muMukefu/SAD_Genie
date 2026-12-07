using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Fetch;
using Genie.Api.Services.Ics;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>用 stub 替代真实网络抓取，验证 CourseService 对 urp 草稿的透传与冲突标注。</summary>
public class UrpFetchTests
{
    private sealed class StubScheduleFetcher : IScheduleFetcher
    {
        public IcsParseResult Result { get; set; } = new();
        public IReadOnlyList<UrpTermOption> Terms { get; set; } = Array.Empty<UrpTermOption>();
        public Task<IcsParseResult> FetchAsync(Guid userId, string studentId, string password,
            int? calendarId = null, string? termName = null, CancellationToken ct = default)
            => Task.FromResult(Result);
        public Task<IReadOnlyList<UrpTermOption>> GetTermsAsync(Guid userId, string studentId, string password,
            CancellationToken ct = default)
            => Task.FromResult(Terms);
    }

    [Fact]
    public async Task PreviewFromUrpAsync_透传草稿并标记SourceUrp()
    {
        var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com");
        var stub = new StubScheduleFetcher { Result = SampleDraft() };
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), stub);

        var result = await courses.PreviewFromUrpAsync(user.Id, "2026001", "pwd", null, null, CancellationToken.None);

        Assert.Equal("urp", result.Source);
        Assert.Equal("2026-2027", result.AcademicYear);
        Assert.Equal("1", result.Semester);
        Assert.Equal(new DateOnly(2026, 9, 14), result.FirstWeekMonday);
        Assert.Single(result.Courses);
        Assert.Equal("抓取课", result.Courses[0].Name);
        Assert.Equal(0, result.ConflictsCount);
    }

    [Fact]
    public async Task PreviewFromUrpAsync_与已有课同时间重叠时标注冲突()
    {
        var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com");

        // 已有课：周一 1-2 节（已确认 + 已选）
        var existing = new CourseOffering
        {
            Name = "已有课", AcademicYear = "2026-2027", Semester = "1",
            Status = CourseStatus.Confirmed,
        };
        db.CourseOfferings.Add(existing);
        db.CourseSchedules.Add(new CourseSchedule
        {
            CourseOffering = existing, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every,
        });
        db.Enrollments.Add(new Enrollment
        {
            UserId = user.Id, CourseOffering = existing,
            Status = EnrollmentStatus.Active, Source = EnrollmentSource.Manual,
        });
        await db.SaveChangesAsync();

        // 抓取草稿也是周一 1-2 节 → 应冲突
        var stub = new StubScheduleFetcher { Result = SampleDraft() };
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), stub);

        var result = await courses.PreviewFromUrpAsync(user.Id, "2026001", "pwd", null, null, CancellationToken.None);
        Assert.Equal(1, result.ConflictsCount);
        Assert.Single(result.Courses[0].Conflicts);
        Assert.Contains("已有课", result.Courses[0].Conflicts[0]);
    }

    [Fact]
    public async Task GetUrpTermsAsync_透传学期列表()
    {
        var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com");
        var terms = new List<UrpTermOption>
        {
            new(122, "2026-2027学年第1学期", 2026, 1, true),
            new(121, "2025-2026学年第2学期", 2025, 2, false),
        };
        var stub = new StubScheduleFetcher { Terms = terms };
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), stub);

        var result = await courses.GetUrpTermsAsync(user.Id, "2026001", "pwd", CancellationToken.None);

        Assert.Equal(2, result.Count);
        Assert.Equal(122, result[0].CalendarId);
        Assert.True(result[0].IsCurrent);
        Assert.Equal("2025-2026学年第2学期", result[1].Name);
    }

    private static IcsParseResult SampleDraft() => new()
    {
        AcademicYear = "2026-2027",
        Semester = "1",
        FirstWeekMonday = new DateOnly(2026, 9, 14),
        Courses = new List<IcsCourseDraft>
        {
            new("抓取课", "CS101", "赵老师", "2026-2027", "1",
                new List<IcsScheduleDraft> { new(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") },
                Array.Empty<string>()),
        },
    };
}
