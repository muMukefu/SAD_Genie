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
    public async Task 分段授课_按课程号合并教师和实际周次_重复导入不新增课次()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "split@example.com");
        // 后半学期先返回，且第 2、3 周停课。
        int[] weeks = [9, 10, 11, 12, 13, 14, 15, 1, 4, 5, 6, 7, 8];
        var events = weeks.Select(w => new ParsedEvent("嵌入式系统", "101099",
            w < 9 ? "郭玉臣" : "吴坚", "智信馆319", 5, 3, 4, w)).ToList();
        var stub = new StubScheduleFetcher { Result = SampleDraft() };
        stub.Result.Courses = IcsCourseAggregator.Aggregate(events, "2026-2027", "1");
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), stub, cache: cache);
        for (int i = 0; i < 2; i++)
        {
            var preview = await service.PreviewFromUrpAsync(user.Id, "test", "test", null, null, default);
            var draft = Assert.Single(preview.Courses);
            Assert.Equal("郭玉臣, 吴坚", draft.Teacher);
            Assert.Equal(2, draft.Schedules.Count);
            Assert.Equal(("郭玉臣", WeekPattern.Custom, "1,4,5,6,7,8"),
                (draft.Schedules[0].Teacher, draft.Schedules[0].WeekPattern, draft.Schedules[0].CustomWeeks));
            Assert.Equal(("吴坚", 9, 15, WeekPattern.Every),
                (draft.Schedules[1].Teacher, draft.Schedules[1].StartWeek, draft.Schedules[1].EndWeek, draft.Schedules[1].WeekPattern));
            var plan = await service.PlanAsync(user.Id, new IcsImportConfirmRequest
                { Token = preview.Token, Courses = preview.Courses.ToList() }, default);
            Assert.Single(plan.Changes);
            var result = await service.ConfirmIcsImportAsync(user.Id,
                new IcsImportConfirmRequest { Token = plan.Token }, default);
            Assert.Equal(1, result.ImportedCount);
            Assert.Equal(draft.Teacher, Assert.Single(result.Courses).Teacher);
            db.ChangeTracker.Clear();
        }
        Assert.Single(db.Enrollments);
        var course = Assert.Single(db.CourseOfferings);
        Assert.Equal("101099", course.Code);
        Assert.Equal(weeks.Order(), db.Set<OfficialSlot>().Select(s => s.Week).OrderBy(w => w).ToList());
        Assert.All(db.Set<OfficialSlot>().ToList(), slot => Assert.Equal(slot.Week < 9 ? "郭玉臣" : "吴坚", slot.Teacher));
        var rows = (await service.GetScheduleAsync(user.Id, course.Id, default))!;
        Assert.Equal(new[] { "郭玉臣", "吴坚" }, rows.Select(s => s.Teacher));
        Assert.All(rows, row => Assert.Equal((5, 3, 4, "智信馆319"), (row.DayOfWeek, row.StartPeriod, row.EndPeriod, row.Classroom)));

        // 只换后半学期教师，预览应明确这是换老师，原排课 ID 不变。
        stub.Result.Courses = IcsCourseAggregator.Aggregate(
            events.Select(e => e.Week >= 9 ? e with { Teacher = "新老师" } : e).ToList(), "2026-2027", "1");
        var changed = await service.PreviewFromUrpAsync(user.Id, "test", "test", null, null, default);
        var change = await service.PlanAsync(user.Id, new IcsImportConfirmRequest
            { Token = changed.Token, Courses = changed.Courses.ToList() }, default);
        Assert.Contains("新增或恢复 0 次，移除 0 次，更新教师 7 次", Assert.Single(change.Changes));
        await service.ConfirmIcsImportAsync(user.Id, new IcsImportConfirmRequest { Token = change.Token }, default);
        db.ChangeTracker.Clear();
        var updated = (await service.GetScheduleAsync(user.Id, course.Id, default))!;
        Assert.Equal(rows.Select(s => s.Id), updated.Select(s => s.Id));
        Assert.Equal("新老师", updated[1].Teacher);
    }

    [Fact]
    public async Task PreviewFromUrpAsync_与已有课同时间重叠时标注冲突()
    {
        var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com");

        // 已有课：周一 1-2 节（已确认 + 已选）
        var existing = await TestDb.CreateCourseAsync(db,user.Id,"已有课");
        db.CourseSchedules.Add(new CourseSchedule
        {
            Enrollment = existing.Enrollments.Single(), DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every,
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

    [Fact]
    public async Task Plan_BindsIdentityAndContents_RejectsStaleTodoChanges()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "urp@example.com");
        var stub = new StubScheduleFetcher { Result = SampleDraft() };
        using var cache = new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions());
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), stub, cache: cache);
        async Task<ImportPlan> Plan()
        {
            var preview = await service.PreviewFromUrpAsync(user.Id, "test", "test", null, null, default);
            var input = new IcsImportConfirmRequest { Token = preview.Token, Courses = preview.Courses.ToList() };
            await Assert.ThrowsAsync<Common.DomainException>(() => service.PlanAsync(Guid.NewGuid(), input, default));
            return await service.PlanAsync(user.Id, input, default);
        }
        async Task<CourseResponse> Confirm(ImportPlan plan) => (await service.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Token = plan.Token }, default)).Courses.Single();
        var first = await Confirm(await Plan());
        var again = await Confirm(await Plan());
        Assert.Equal(first.EnrollmentId, again.EnrollmentId);
        stub.Result.Courses[0] = stub.Result.Courses[0] with { Code = "CS102" };
        var previous = await Plan();
        var todos = new TodoService(db, new ReminderPlanner(db));
        var linked = await todos.CreateAsync(user.Id, new DTOs.Events.CreateTodoRequest
        {
            Title = "联动", Scope = EventScope.Personal, DueTime = DateTimeOffset.UtcNow.AddDays(5),
            LinkedEnrollmentId = first.EnrollmentId
        }, default);
        var error = await Assert.ThrowsAsync<Common.DomainException>(() => Confirm(previous));
        Assert.Equal(409, error.Status);
        Assert.NotNull(await todos.GetAsync(user.Id, linked.Id, default));
        var current = await Plan();
        Assert.Contains(current.Changes, c => c.Contains("联动"));
        await Confirm(current);
        Assert.Null(await todos.GetAsync(user.Id, linked.Id, default));
    }
}
