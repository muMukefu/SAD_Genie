using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 课程模块：BR1 待确认流程、课表查询、部分更新、退课级联清理。
/// </summary>
public class CourseTests
{
    private static async Task<(GenieDbContext Db, CourseService Courses, User User)> SetupAsync()
    {
        var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, $"u-{Guid.NewGuid():N}@test.com");
        var courses = new CourseService(db, new ReminderPlanner(db));
        return (db, courses, user);
    }

    private static CreateCourseRequest NewCourseRequest(string name = "数据库系统") => new()
    {
        Name = name,
        Code = "CS301",
        Teacher = "张教授",
        AcademicYear = "2026-2027",
        Semester = "1"
    };

    [Fact]
    public async Task Create_SetsPendingStatus_WithoutBoard()
    {
        var (db, courses, user) = await SetupAsync();

        var result = await courses.CreateAsync(user.Id, NewCourseRequest(), CancellationToken.None);

        Assert.Equal(CourseStatus.Pending, result.Status);
        Assert.Equal(Guid.Empty, result.BoardId);
        Assert.False(await db.CourseBoards.AnyAsync(b => b.CourseOfferingId == result.Id));
    }

    [Fact]
    public async Task Confirm_ActivatesCourse_AndCreatesBoard()
    {
        var (db, courses, user) = await SetupAsync();
        var created = await courses.CreateAsync(user.Id, NewCourseRequest(), CancellationToken.None);

        var confirmed = await courses.ConfirmAsync(user.Id, created.Id, CancellationToken.None);

        Assert.NotNull(confirmed);
        Assert.Equal(CourseStatus.Confirmed, confirmed!.Status);
        Assert.NotEqual(Guid.Empty, confirmed.BoardId);
        Assert.True(await db.CourseBoards.AnyAsync(b => b.CourseOfferingId == created.Id));
    }

    [Fact]
    public async Task Confirm_IsIdempotent_DoesNotDuplicateBoard()
    {
        var (db, courses, user) = await SetupAsync();
        var created = await courses.CreateAsync(user.Id, NewCourseRequest(), CancellationToken.None);

        await courses.ConfirmAsync(user.Id, created.Id, CancellationToken.None);
        var second = await courses.ConfirmAsync(user.Id, created.Id, CancellationToken.None);

        Assert.NotNull(second);
        Assert.Equal(CourseStatus.Confirmed, second!.Status);
        Assert.Equal(1, await db.CourseBoards.CountAsync(b => b.CourseOfferingId == created.Id));
    }

    [Fact]
    public async Task Confirm_NotEnrolled_ReturnsNull()
    {
        var (db, courses, user) = await SetupAsync();
        var other = await TestDb.CreateUserAsync(db, $"other-{Guid.NewGuid():N}@test.com");
        var created = await courses.CreateAsync(user.Id, NewCourseRequest(), CancellationToken.None);

        var result = await courses.ConfirmAsync(other.Id, created.Id, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetSchedule_NotEnrolled_ReturnsNull()
    {
        var (db, courses, user) = await SetupAsync();
        var other = await TestDb.CreateUserAsync(db, $"other-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");

        var result = await courses.GetScheduleAsync(other.Id, course.Id, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetSchedule_ReturnsOrderedSchedules()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");
        db.CourseSchedules.AddRange(
            new CourseSchedule { CourseOfferingId = course.Id, DayOfWeek = 3, StartPeriod = 5, EndPeriod = 6, StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every, Classroom = "A301" },
            new CourseSchedule { CourseOfferingId = course.Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2, StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every, Classroom = "B202" });
        await db.SaveChangesAsync();

        var result = await courses.GetScheduleAsync(user.Id, course.Id, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(2, result!.Count);
        Assert.Equal(1, result[0].DayOfWeek);
        Assert.Equal(3, result[1].DayOfWeek);
    }

    [Fact]
    public async Task Update_PartialUpdate_OnlyChangesProvidedFields()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");

        var updated = await courses.UpdateAsync(user.Id, course.Id,
            new UpdateCourseRequest { Name = "操作系统原理" }, CancellationToken.None);

        Assert.NotNull(updated);
        Assert.Equal("操作系统原理", updated!.Name);
        Assert.Equal(course.Code, updated.Code);       // 未传字段保持不变
        Assert.Equal(course.Teacher, updated.Teacher);
        var board = await db.CourseBoards.SingleAsync(b => b.CourseOfferingId == course.Id);
        Assert.Equal("操作系统原理", board.Name);       // 课程名变更同步板块名
    }

    [Fact]
    public async Task Update_NotEnrolled_ReturnsNull()
    {
        var (db, courses, user) = await SetupAsync();
        var other = await TestDb.CreateUserAsync(db, $"other-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");

        var result = await courses.UpdateAsync(other.Id, course.Id,
            new UpdateCourseRequest { Name = "x" }, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task Delete_WhenOthersEnrolled_KeepsCourse()
    {
        var (db, courses, user) = await SetupAsync();
        var mate = await TestDb.CreateUserAsync(db, $"mate-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "数据库系统");
        db.Enrollments.Add(new Enrollment { UserId = mate.Id, CourseOfferingId = course.Id, Status = EnrollmentStatus.Active, Source = EnrollmentSource.Manual });
        await db.SaveChangesAsync();

        var ok = await courses.DeleteAsync(user.Id, course.Id, CancellationToken.None);

        Assert.True(ok);
        Assert.True(await db.CourseOfferings.AnyAsync(c => c.Id == course.Id));           // 课程保留
        Assert.False(await db.Enrollments.AnyAsync(e => e.UserId == user.Id && e.CourseOfferingId == course.Id)); // user1 已退课
        Assert.True(await db.Enrollments.AnyAsync(e => e.UserId == mate.Id && e.CourseOfferingId == course.Id));  // mate 仍在
    }

    [Fact]
    public async Task Delete_WhenLastStudent_RemovesCourseAndTodos()
    {
        var (db, courses, user) = await SetupAsync();
        var created = await courses.CreateAsync(user.Id, NewCourseRequest(), CancellationToken.None);
        await courses.ConfirmAsync(user.Id, created.Id, CancellationToken.None);
        db.Todos.Add(new Todo
        {
            Type = TodoType.Assignment,
            Scope = EventScope.Course,
            Title = "第一次作业",
            CourseOfferingId = created.Id,
            CreatedByUserId = user.Id,
            DueTime = DateTimeOffset.UtcNow.AddDays(7)
        });
        await db.SaveChangesAsync();

        var ok = await courses.DeleteAsync(user.Id, created.Id, CancellationToken.None);

        Assert.True(ok);
        Assert.False(await db.CourseOfferings.AnyAsync(c => c.Id == created.Id));  // 课程本体删除
        Assert.False(await db.CourseBoards.AnyAsync(b => b.CourseOfferingId == created.Id)); // 板块级联删除
        Assert.False(await db.Todos.AnyAsync(t => t.CourseOfferingId == created.Id));       // 待办手动清理
    }

    [Fact]
    public async Task Delete_NotEnrolled_ReturnsFalse()
    {
        var (db, courses, user) = await SetupAsync();
        var other = await TestDb.CreateUserAsync(db, $"other-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");

        var ok = await courses.DeleteAsync(other.Id, course.Id, CancellationToken.None);

        Assert.False(ok);
        Assert.True(await db.CourseOfferings.AnyAsync(c => c.Id == course.Id));
    }
}
