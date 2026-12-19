using Genie.Api.Common;
using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Ics;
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
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        return (db, courses, user);
    }

    private static CreateCourseRequest NewCourseRequest(string name = "数据库系统") => new()
    {
        Name = name,
        Code = "CS301",
        Teacher = "张教授",
        AcademicYear = "2026-2027",
        Semester = "1",
        Schedules = new()
        {
            new WeekScheduleInput
            {
                DayOfWeek = 1,
                StartPeriod = 1,
                EndPeriod = 2,
                StartWeek = 1,
                EndWeek = 16,
                WeekPattern = WeekPattern.Every,
                Classroom = "A101"
            }
        }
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
    public async Task Create_WritesSchedulesTogetherWithCourse()
    {
        var (db, courses, user) = await SetupAsync();

        var result = await courses.CreateAsync(user.Id, NewCourseRequest(), CancellationToken.None);

        var schedule = Assert.Single(await db.CourseSchedules.Where(s => s.Enrollment.CourseOfferingId == result.Id).ToListAsync());
        Assert.Equal(1, schedule.DayOfWeek);
        Assert.Equal(1, schedule.StartPeriod);
        Assert.Equal(2, schedule.EndPeriod);
        Assert.Equal("A101", schedule.Classroom);
    }

    [Fact]
    public async Task Create_WithManualFirstWeek_SetsUserTermCalendar()
    {
        var (db, courses, user) = await SetupAsync();
        var request = NewCourseRequest();
        request.FirstWeekMonday = new DateOnly(2026, 9, 14);

        await courses.CreateAsync(user.Id, request, CancellationToken.None);

        var calendar = Assert.Single(await db.TermCalendars.Where(t => t.UserId == user.Id).ToListAsync());
        Assert.Equal(new DateOnly(2026, 9, 14), calendar.FirstWeekMonday);
        Assert.NotNull(await courses.GetTermCalendarAsync(user.Id, "2026-2027", "1", CancellationToken.None));
    }

    [Fact]
    public async Task Create_RejectsNonMondayFirstWeek()
    {
        var (_, courses, user) = await SetupAsync();
        var request = NewCourseRequest();
        request.FirstWeekMonday = new DateOnly(2026, 9, 15);

        await Assert.ThrowsAsync<DomainException>(() => courses.CreateAsync(user.Id, request, CancellationToken.None));
    }

    [Fact]
    public async Task Create_WithoutSchedules_Throws()
    {
        var (_, courses, user) = await SetupAsync();

        var request = NewCourseRequest();
        request.Schedules.Clear();

        await Assert.ThrowsAsync<DomainException>(
            () => courses.CreateAsync(user.Id, request, CancellationToken.None));
    }

    [Fact]
    public async Task Create_ConflictsWithExistingSchedule_Throws()
    {
        var (db, courses, user) = await SetupAsync();
        var existing = await TestDb.CreateCourseAsync(db, user.Id, "已有课");
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = existing.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        });
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<DomainException>(
            () => courses.CreateAsync(user.Id, NewCourseRequest(), CancellationToken.None));

        Assert.Contains("已有课", error.Message);
        Assert.Equal(0, await db.CourseOfferings.CountAsync(c => c.Name == "数据库系统"));
    }

    [Fact]
    public async Task Create_单双周不重叠_不算冲突()
    {
        var (db, courses, user) = await SetupAsync();
        var existing = await TestDb.CreateCourseAsync(db, user.Id, "单周课");
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = existing.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Odd
        });
        await db.SaveChangesAsync();

        var request = NewCourseRequest();
        request.Schedules[0].WeekPattern = WeekPattern.Even;

        var result = await courses.CreateAsync(user.Id, request, CancellationToken.None);

        // 单周 vs 双周没有共同生效的周次，全周校验下应放行
        Assert.NotEqual(Guid.Empty, result.Id);
        Assert.Equal(1, await db.CourseSchedules.CountAsync(s => s.Enrollment.CourseOfferingId == result.Id));
    }

    [Fact]
    public async Task Create_学期中文写法_统一存成数字()
    {
        var (db, courses, user) = await SetupAsync();
        var request = NewCourseRequest();
        request.Semester = "第一学期";

        var created = await courses.CreateAsync(user.Id, request, CancellationToken.None);

        Assert.Equal("1", (await db.CourseOfferings.SingleAsync(c => c.Id == created.Id)).Semester);
    }

    [Fact]
    public async Task Update_禁止个人修改公共学期()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");

        await Assert.ThrowsAsync<DomainException>(() => courses.UpdateAsync(user.Id, course.Id,
            new UpdateCourseRequest { Semester = "第二学期" }, CancellationToken.None));

        Assert.Equal("1", (await db.CourseOfferings.SingleAsync(c => c.Id == course.Id)).Semester);
    }

    [Fact]
    public async Task ConfirmIcsImport_学期写法不同_仍命中同一门课()
    {
        var (db, courses, user) = await SetupAsync();
        // 模拟历史数据：手动建的课学期存的是「第一学期」
        var legacy = new CourseOffering
        {
            Name = "导入课", Code = "C001", AcademicYear = "2026-2027", Semester = "第一学期",
            Status = CourseStatus.Confirmed
        };
        db.AddRange(legacy, new CourseBoard { Name = "导入课", CourseOffering = legacy });
        db.Enrollments.Add(new Enrollment
        {
            UserId = user.Id, CourseOffering = legacy,
            Status = EnrollmentStatus.Active, Source = EnrollmentSource.Manual
        });
        await db.SaveChangesAsync();

        var draft = new IcsCourseDraft("导入课", "C001", null, "2026-2027", "1",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") }, Array.Empty<string>());
        await courses.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Source = "urp", Courses = new() { draft } }, default);

        // 「第一学期」与「1」视为同一学期，不应重复建课
        Assert.Equal(1, await db.CourseOfferings.CountAsync(c => c.Name == "导入课"));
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
            new CourseSchedule { EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 3, StartPeriod = 5, EndPeriod = 6, StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every, Classroom = "A301" },
            new CourseSchedule { EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2, StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every, Classroom = "B202" });
        await db.SaveChangesAsync();

        var result = await courses.GetScheduleAsync(user.Id, course.Id, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(2, result!.Count);
        Assert.Equal(1, result[0].DayOfWeek);
        Assert.Equal(3, result[1].DayOfWeek);
    }

    [Fact]
    public async Task AddSchedules_与已有课表冲突_抛异常()
    {
        var (db, courses, user) = await SetupAsync();
        var existing = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = existing.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        });
        var other = await TestDb.CreateCourseAsync(db, user.Id, "编译原理");
        await db.SaveChangesAsync();

        var error = await Assert.ThrowsAsync<DomainException>(() => courses.AddSchedulesAsync(
            user.Id, other.Id,
            new AddSchedulesRequest
            {
                Schedules = new()
                {
                    new WeekScheduleInput
                    {
                        DayOfWeek = 1, StartPeriod = 2, EndPeriod = 3,
                        StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
                    }
                }
            }, CancellationToken.None));

        Assert.Contains("操作系统", error.Message);
        Assert.Equal(0, await db.CourseSchedules.CountAsync(s => s.Enrollment.CourseOfferingId == other.Id));
    }

    [Fact]
    public async Task AddSchedules_单双周不重叠_可以追加()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Odd
        });
        await db.SaveChangesAsync();

        var added = await courses.AddSchedulesAsync(user.Id, course.Id,
            new AddSchedulesRequest
            {
                Schedules = new()
                {
                    new WeekScheduleInput
                    {
                        DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
                        StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Even,
                        Classroom = "B202"
                    }
                }
            }, CancellationToken.None);

        Assert.NotNull(added);
        Assert.Single(added!);
        Assert.Equal("B202", added![0].Classroom);
    }

    [Fact]
    public async Task AddSchedules_未选课_返回Null()
    {
        var (db, courses, user) = await SetupAsync();
        var other = await TestDb.CreateUserAsync(db, $"other-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");

        var result = await courses.AddSchedulesAsync(other.Id, course.Id,
            new AddSchedulesRequest
            {
                Schedules = new()
                {
                    new WeekScheduleInput
                    {
                        DayOfWeek = 2, StartPeriod = 1, EndPeriod = 2,
                        StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
                    }
                }
            }, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task UpdateSchedule_改时间成功_不与自身冲突()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");
        var schedule = new CourseSchedule
        {
            EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        };
        db.CourseSchedules.Add(schedule);
        await db.SaveChangesAsync();

        var updated = await courses.UpdateScheduleAsync(user.Id, course.Id, schedule.Id,
            new WeekScheduleInput
            {
                DayOfWeek = 3, StartPeriod = 5, EndPeriod = 6,
                StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every, Classroom = "C303"
            }, CancellationToken.None);

        Assert.NotNull(updated);
        Assert.Equal(3, updated!.DayOfWeek);
        Assert.Equal(5, updated.StartPeriod);
        Assert.Equal("C303", updated.Classroom);
    }

    [Fact]
    public async Task UpdateSchedule_与同课程另一条排课冲突_拒绝()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");
        var first = new CourseSchedule
        {
            EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        };
        var second = new CourseSchedule
        {
            EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 3, StartPeriod = 3, EndPeriod = 4,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        };
        db.CourseSchedules.AddRange(first, second);
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<DomainException>(() => courses.UpdateScheduleAsync(
            user.Id, course.Id, second.Id,
            new WeekScheduleInput
            {
                DayOfWeek = 1, StartPeriod = 2, EndPeriod = 3,
                StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
            }, CancellationToken.None));

        Assert.Equal(3, (await db.CourseSchedules.SingleAsync(s => s.Id == second.Id)).DayOfWeek);
    }

    [Fact]
    public async Task DeleteSchedule_删除后不再返回()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");
        var schedule = new CourseSchedule
        {
            EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = 2, StartPeriod = 3, EndPeriod = 4,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        };
        db.CourseSchedules.Add(schedule);
        await db.SaveChangesAsync();

        Assert.True(await courses.DeleteScheduleAsync(user.Id, course.Id, schedule.Id, CancellationToken.None));
        Assert.Empty(await courses.GetScheduleAsync(user.Id, course.Id, CancellationToken.None) ?? Array.Empty<CourseScheduleResponse>());
    }

    [Fact]
    public async Task Update_PartialUpdate_OnlyChangesProvidedFields()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "操作系统");

        var updated = await courses.UpdateAsync(user.Id, course.Id,
            new UpdateCourseRequest { DisplayName = "操作系统原理" }, CancellationToken.None);

        Assert.NotNull(updated);
        Assert.Equal("操作系统原理", updated!.Name);
        Assert.Equal(course.Code, updated.Code);       // 未传字段保持不变
        Assert.Equal(course.Teacher, updated.Teacher);
        var board = await db.CourseBoards.SingleAsync(b => b.CourseOfferingId == course.Id);
        Assert.Equal("操作系统", board.Name);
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
        Assert.False(await db.Enrollments.AnyAsync(e => e.Status == EnrollmentStatus.Active && e.UserId == user.Id && e.CourseOfferingId == course.Id)); // user1 已退课
        Assert.True(await db.Enrollments.AnyAsync(e => e.UserId == mate.Id && e.CourseOfferingId == course.Id));  // mate 仍在
    }

    [Fact]
    public async Task Delete_WhenLastStudent_KeepsCourseAndPublicTodos()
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
        Assert.True(await db.CourseOfferings.AnyAsync(c => c.Id == created.Id));
        Assert.True(await db.CourseBoards.AnyAsync(b => b.CourseOfferingId == created.Id));
        Assert.True(await db.Todos.AnyAsync(t => t.CourseOfferingId == created.Id));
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

    [Fact]
    public async Task BatchUnenroll_一次退掉多门课程_并去重()
    {
        var (db, courses, user) = await SetupAsync();
        var first = await TestDb.CreateCourseAsync(db, user.Id, "课A");
        var second = await TestDb.CreateCourseAsync(db, user.Id, "课B");
        var third = await TestDb.CreateCourseAsync(db, user.Id, "课C");

        var result = await courses.BatchUnenrollAsync(user.Id,
            new BatchUnenrollRequest { CourseIds = new() { first.Id, second.Id, third.Id, first.Id } },
            CancellationToken.None);

        Assert.Equal(4, result.RequestedCount);
        Assert.Equal(3, result.DistinctCount);
        Assert.Equal(3, result.DeletedCount);
        Assert.Empty(await courses.GetMineAsync(user.Id, CancellationToken.None));
        Assert.Equal(3, await db.CourseOfferings.CountAsync());
    }

    [Fact]
    public async Task BatchUnenroll_跳过未选课程_并保留他人仍在的课程()
    {
        var (db, courses, user) = await SetupAsync();
        var mate = await TestDb.CreateUserAsync(db, $"mate-{Guid.NewGuid():N}@test.com");
        var mine = await TestDb.CreateCourseAsync(db, user.Id, "我的课");
        var shared = await TestDb.CreateCourseAsync(db, mate.Id, "共享课");
        db.Enrollments.Add(new Enrollment
        {
            UserId = user.Id, CourseOfferingId = shared.Id,
            Status = EnrollmentStatus.Active, Source = EnrollmentSource.Urp
        });
        var notMine = await TestDb.CreateCourseAsync(db, mate.Id, "别人的课");
        await db.SaveChangesAsync();

        var result = await courses.BatchUnenrollAsync(user.Id,
            new BatchUnenrollRequest { CourseIds = new() { mine.Id, shared.Id, notMine.Id } },
            CancellationToken.None);

        Assert.Equal(2, result.DeletedCount);
        Assert.True(await db.CourseOfferings.AnyAsync(c => c.Id == mine.Id));
        Assert.True(await db.CourseOfferings.AnyAsync(c => c.Id == shared.Id));     // 仍有他人 → 课程保留
        Assert.True(await db.CourseOfferings.AnyAsync(c => c.Id == notMine.Id));    // 未选课 → 跳过
        Assert.False(await db.Enrollments.AnyAsync(e => e.Status == EnrollmentStatus.Active && e.UserId == user.Id && e.CourseOfferingId == shared.Id));
    }

    [Fact]
    public async Task BatchUnenroll_空列表_抛异常()
    {
        var (_, courses, user) = await SetupAsync();

        await Assert.ThrowsAsync<DomainException>(() => courses.BatchUnenrollAsync(
            user.Id, new BatchUnenrollRequest(), CancellationToken.None));
    }

    private const string MiniIcsWithMonday =
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nX-WR-CALNAME:同济课表 2026-2027学年度第1学期\r\n" +
        "BEGIN:VEVENT\r\nUID:w1@tongji\r\nSUMMARY:第 1 教学周\r\nTRANSP:TRANSPARENT\r\nDTSTART;VALUE=DATE:20260914\r\nEND:VEVENT\r\n" +
        "BEGIN:VEVENT\r\nUID:c1@tongji\r\nSUMMARY:新课\r\nDESCRIPTION:教师: 李老师\\n代码: C002 (计科)\r\n" +
        "DTSTART;TZID=Asia/Shanghai:20260914T080000\r\nDTEND;TZID=Asia/Shanghai:20260914T093500\r\nEND:VEVENT\r\n" +
        "END:VCALENDAR\r\n";

    [Fact]
    public async Task PreviewIcsImport_不入库_并标注与已有课冲突()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "preview@test.com");
        var existing = await TestDb.CreateCourseAsync(db, user.Id, "已有课");
        // 已有课占 周一 1-2 节
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = existing.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        });
        await db.SaveChangesAsync();

        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var preview = await courses.PreviewIcsImportAsync(
            user.Id, MiniIcsWithMonday, "mini.ics", null, null, null, default);

        Assert.Equal("2026-2027", preview.AcademicYear);
        Assert.Equal("1", preview.Semester);
        var draft = Assert.Single(preview.Courses);
        Assert.Equal("新课", draft.Name);
        Assert.Equal("李老师", draft.Teacher);
        Assert.Equal("C002", draft.Code);
        Assert.Equal(1, preview.ConflictsCount);
        Assert.Contains(draft.Conflicts, c => c.Contains("已有课"));

        // 预览不入库
        Assert.Equal(1, await db.CourseOfferings.CountAsync());
        Assert.Equal(0, await db.ImportHistories.CountAsync());
    }

    [Fact]
    public async Task ConfirmIcsImport_写入课程板块排课选课与历史()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "confirm@test.com");
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);

        var draft = new IcsCourseDraft("导入课", "C001", "张老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") },
            Array.Empty<string>());
        var resp = await courses.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Source = "x.ics", Courses = new() { draft } }, default);

        Assert.Equal(1, resp.ImportedCount);
        var course = await db.CourseOfferings.FirstAsync(c => c.Name == "导入课");
        Assert.Equal(CourseStatus.Confirmed, course.Status);     // 导入即确认
        Assert.NotNull(await db.CourseBoards.FirstOrDefaultAsync(b => b.CourseOfferingId == course.Id));
        var schedule = Assert.Single(await db.CourseSchedules.Where(s => s.Enrollment.CourseOfferingId == course.Id).ToListAsync());
        Assert.Equal(1, schedule.DayOfWeek);
        Assert.True(await db.Enrollments.AnyAsync(e => e.UserId == user.Id && e.CourseOfferingId == course.Id
            && e.Status == EnrollmentStatus.Active && e.Source == EnrollmentSource.ICS));
        var history = Assert.Single(await db.ImportHistories.Where(h => h.UserId == user.Id).ToListAsync());
        Assert.Equal(ImportStatus.Success, history.Status);
        Assert.Equal(1, history.ImportedCount);
    }

    [Fact]
    public async Task ConfirmIcsImport_同名课已存在_只加选课不重复建课()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "dup@test.com");
        var existing = await TestDb.CreateCourseAsync(db, user.Id, "导入课");

        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var draft = new IcsCourseDraft("导入课", existing.Code, null, "2026-2027", "1",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") }, Array.Empty<string>());
        await courses.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Source = "x.ics", Courses = new() { draft } }, default);

        Assert.Equal(1, await db.CourseOfferings.CountAsync(c => c.Name == "导入课"));
    }

    [Fact]
    public async Task ConfirmIcsImport_补齐相同课程号后合并课程_保留不同任课教师和教室()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "split-ics@test.com");
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var drafts = IcsCourseAggregator.Aggregate([
            new ParsedEvent("嵌入式系统", null, "吴坚", "A101", 5, 3, 4, 9),
            new ParsedEvent("嵌入式系统", null, "郭玉臣", "B202", 5, 3, 4, 1)
        ], "2026-2027", "1");
        Assert.Equal(2, drafts.Count);
        var request = new IcsImportConfirmRequest { Source = "test.ics",
            Courses = drafts.Select(d => d with { Code = "101099" }).ToList() };
        var result = await service.ConfirmIcsImportAsync(user.Id, request, default);
        Assert.Equal("郭玉臣, 吴坚", Assert.Single(result.Courses).Teacher);
        Assert.Equal(2, await db.CourseSchedules.CountAsync());
        Assert.Single(db.Enrollments);

        request.Courses[0] = request.Courses[0] with { Name = "嵌入式系统（后半学期）" };
        var imported = await service.ConfirmIcsImportAsync(user.Id, request, default);
        Assert.Equal(result.Courses[0].Id, Assert.Single(imported.Courses).Id);
        var rows = await service.GetScheduleAsync(user.Id, result.Courses[0].Id, default);
        Assert.Equal(new (string?, string?)[] { ("郭玉臣", "B202"), ("吴坚", "A101") },
            rows!.Select(s => (s.Teacher, s.Classroom)));
    }

    [Fact]
    public async Task 每周换老师_同号异名合为一门_同课次可合授_首页只展示本周教师()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "rotate@test.com");
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var home = new HomeService(db, new TodoService(db, new ReminderPlanner(db)));
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(8)).DateTime);
        int day = ((int)today.DayOfWeek + 6) % 7 + 1;
        var monday = today.AddDays(1 - day);
        var events = Enumerable.Range(1, 16).Select(week => new ParsedEvent(
            $"轮讲课（第{week}讲）", " 099 ", $"教师{week}", "A", day, 1, 2, week)).ToList();
        events.Add(events[7] with { Teacher = "助教", Code = "099" });
        events.Add(events[7]);
        var draft = Assert.Single(IcsCourseAggregator.Aggregate(events, "2026-2027", "1"));
        Assert.Equal(16, draft.Schedules.Count);
        foreach (int week in new[] { 1, 8, 9, 16 })
        {
            var result = await service.ConfirmIcsImportAsync(user.Id, new IcsImportConfirmRequest
            {
                Source = "rotate.ics", Courses = [draft], FirstWeekMonday = monday.AddDays(-7 * (week - 1))
            }, default);
            Assert.Equal(1, result.ImportedCount);
            var agenda = await home.GetAgendaAsync(user.Id, 480, 1, null, default);
            var lesson = Assert.Single(Assert.Single(agenda.Days).Courses);
            Assert.Equal(week, lesson.Week);
            Assert.Equal(week == 8 ? "教师8, 助教" : $"教师{week}", lesson.Teacher);
        }
        Assert.Single(db.CourseOfferings);
        Assert.Equal(16, await db.CourseSchedules.CountAsync());
    }

    [Fact]
    public async Task 手动排课_可设置和清空分周教师_课程汇总保留默认教师()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "manual-teachers@test.com");
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var request = NewCourseRequest();
        request.Schedules[0].EndWeek = 8;
        var second = new WeekScheduleInput
        {
            DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2, StartWeek = 9, EndWeek = 16, Teacher = " 吴坚 "
        };
        request.Schedules.Add(second);
        var course = await service.CreateAsync(user.Id, request, default);
        Assert.Equal("张教授, 吴坚", course.ScheduledTeachers);
        var rows = (await service.GetScheduleAsync(user.Id, course.Id, default))!;
        Assert.Null(rows[0].Teacher);
        Assert.Equal("吴坚", rows[1].Teacher);
        second.Teacher = null;
        var edited = await service.UpdateScheduleAsync(user.Id, course.Id, rows[1].Id, second, default);
        Assert.NotNull(edited);
        Assert.Null(edited.Teacher);
        Assert.Equal("张教授", Assert.Single(await service.GetMineAsync(user.Id, default)).ScheduledTeachers);
    }

    [Fact]
    public async Task ConfirmIcsImport_同号重导_仅更新个人资料与排课()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "teacher@test.com");
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);

        // 同号只有一门课，私人来源不能改写公共教师
        var first = new IcsCourseDraft("高等数学", "MTH001", "张老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") },
            Array.Empty<string>());
        var second = new IcsCourseDraft("高等数学", "MTH001", "李老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(3, 3, 4, 1, 16, WeekPattern.Every, null, "B202") },
            Array.Empty<string>());

        await courses.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Source = "urp", Courses = new() { first } }, default);
        await courses.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Source = "urp", Courses = new() { second } }, default);

        Assert.Equal("张老师", (await db.CourseOfferings.SingleAsync()).Teacher);
        Assert.Equal("李老师", (await courses.GetMineAsync(user.Id, default)).Single().Teacher);
        Assert.Equal("B202", (await db.CourseSchedules.SingleAsync()).Classroom);
    }

    [Fact]
    public async Task ConfirmIcsImport_两个账号同代码同教师_共用课程但各自排课都保留()
    {
        await using var db = TestDb.Create();
        var userA = await TestDb.CreateUserAsync(db, "a@test.com");
        var userB = await TestDb.CreateUserAsync(db, "b@test.com");
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);

        // 身份完全一致 → 共用同一门课；但两人的上课时间不同，不能互相覆盖
        var draftA = new IcsCourseDraft("高等数学", "MTH001", "张老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") },
            Array.Empty<string>());
        var draftB = new IcsCourseDraft("高等数学", "MTH001", "张老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(3, 3, 4, 1, 16, WeekPattern.Every, null, "C303") },
            Array.Empty<string>());

        await courses.ConfirmIcsImportAsync(userA.Id,
            new IcsImportConfirmRequest { Source = "urp", Courses = new() { draftA } }, default);
        await courses.ConfirmIcsImportAsync(userB.Id,
            new IcsImportConfirmRequest { Source = "urp", Courses = new() { draftB } }, default);

        var course = await db.CourseOfferings.SingleAsync(c => c.Name == "高等数学");
        Assert.Equal(2, await db.Enrollments.CountAsync(e => e.CourseOfferingId == course.Id));
        var schedules = await db.CourseSchedules.Where(s => s.Enrollment.CourseOfferingId == course.Id).ToListAsync();
        Assert.Equal(2, schedules.Count);
        Assert.Contains(schedules, s => s.DayOfWeek == 1 && s.Classroom == "A101");
        Assert.Contains(schedules, s => s.DayOfWeek == 3 && s.Classroom == "C303");
    }

    [Fact]
    public async Task ConfirmIcsImport_重复导入同一门课_不重复建课也不重复加排课()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "again@test.com");
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);

        var draft = new IcsCourseDraft("大学英语", "ENG001", "王老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(2, 3, 4, 1, 16, WeekPattern.Every, null, "D404") },
            Array.Empty<string>());
        for (int i = 0; i < 2; i++)
        {
            await courses.ConfirmIcsImportAsync(user.Id,
                new IcsImportConfirmRequest { Source = "urp", Courses = new() { draft } }, default);
        }

        var course = await db.CourseOfferings.SingleAsync(c => c.Name == "大学英语");
        Assert.Equal(1, await db.Enrollments.CountAsync(e => e.CourseOfferingId == course.Id));
        Assert.Equal(1, await db.CourseSchedules.CountAsync(s => s.Enrollment.CourseOfferingId == course.Id));
    }

    [Fact]
    public async Task ConfirmIcsImport_同代码不同学年_拒绝重复建课()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "year@test.com");
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);

        var lastYear = new IcsCourseDraft("线性代数", "MTH002", "赵老师", "2025-2026", "2",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") }, Array.Empty<string>());
        var thisYear = new IcsCourseDraft("线性代数", "MTH002", "赵老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") }, Array.Empty<string>());

        await courses.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Source = "urp", Courses = new() { lastYear } }, default);
        await Assert.ThrowsAsync<DomainException>(() => courses.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Source = "urp", Courses = new() { thisYear } }, default));

        Assert.Equal(1, await db.CourseOfferings.CountAsync(c => c.Name == "线性代数"));
    }

    [Fact]
    public async Task ConfirmIcsImport_带第一周周一_落库并可查询()
    {
        var (db, courses, user) = await SetupAsync();
        var draft = new IcsCourseDraft("导入课", "C001", "张老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") },
            Array.Empty<string>());

        await courses.ConfirmIcsImportAsync(user.Id, new IcsImportConfirmRequest
        {
            Source = "urp",
            Courses = new() { draft },
            FirstWeekMonday = new DateOnly(2026, 9, 14)
        }, CancellationToken.None);

        // 查询时学期写中文也应命中（内部按归一后的「1」查）
        var calendar = await courses.GetTermCalendarAsync(user.Id, "2026-2027", "第一学期", CancellationToken.None);
        Assert.NotNull(calendar);
        Assert.Equal(new DateOnly(2026, 9, 14), calendar!.FirstWeekMonday);
        Assert.Equal("1", calendar.Semester);
    }

    [Fact]
    public async Task ConfirmIcsImport_再次导入_更新教学周锚点不重复插入()
    {
        var (db, courses, user) = await SetupAsync();
        var draft = new IcsCourseDraft("导入课", "C001", "张老师", "2026-2027", "1",
            new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "A101") }, Array.Empty<string>());

        foreach (var monday in new[] { new DateOnly(2026, 9, 14), new DateOnly(2026, 9, 21) })
        {
            await courses.ConfirmIcsImportAsync(user.Id, new IcsImportConfirmRequest
            {
                Source = "urp",
                Courses = new() { draft },
                FirstWeekMonday = monday
            }, CancellationToken.None);
        }

        var calendar = Assert.Single(await db.TermCalendars.ToListAsync());
        Assert.Equal(new DateOnly(2026, 9, 21), calendar.FirstWeekMonday);
    }

    [Fact]
    public async Task GetTermCalendar_未导入过_返回Null()
    {
        var (_, courses, user) = await SetupAsync();

        var calendar = await courses.GetTermCalendarAsync(user.Id, "2026-2027", "1", CancellationToken.None);

        Assert.Null(calendar);
    }

    [Fact]
    public async Task GetImportHistory_按时间倒序返回()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "hist@test.com");
        db.ImportHistories.AddRange(
            new ImportHistory { UserId = user.Id, Source = "a.ics", Status = ImportStatus.Success, ImportedCount = 3, CreatedAt = DateTime.Now.AddDays(-1) },
            new ImportHistory { UserId = user.Id, Source = "b.ics", Status = ImportStatus.Success, ImportedCount = 1, CreatedAt = DateTime.Now });
        await db.SaveChangesAsync();

        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var list = await courses.GetImportHistoryAsync(user.Id, default);

        Assert.Equal(2, list.Count);
        Assert.Equal("b.ics", list[0].Source);   // 最新在前
    }

    private static WeekImportRequest NewWeekImport(Guid courseId, params WeekScheduleInput[] schedules) => new()
    {
        CourseId = courseId,
        Schedules = schedules.ToList()
    };

    private static WeekScheduleInput Mon12Every(int startWeek = 1, int endWeek = 16) => new()
    {
        DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
        StartWeek = startWeek, EndWeek = endWeek, WeekPattern = WeekPattern.Every
    };

    [Fact]
    public async Task ImportSchedules_追加排课_支持单双周与自定义周并规范化()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "手动课");

        var resp = await courses.ImportSchedulesAsync(user.Id, 5, NewWeekImport(course.Id,
            new WeekScheduleInput
            {
                DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
                StartWeek = 1, EndWeek = 8, WeekPattern = WeekPattern.Odd
            },
            new WeekScheduleInput
            {
                DayOfWeek = 3, StartPeriod = 5, EndPeriod = 6,
                StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Custom,
                CustomWeeks = "3, 1, 5, 1"   // 含重复与空白，应去重排序
            }), CancellationToken.None);

        Assert.NotNull(resp);
        Assert.Equal(2, resp!.ImportedCount);
        Assert.Equal(5, resp.Week);

        var saved = await courses.GetScheduleAsync(user.Id, course.Id, CancellationToken.None);
        Assert.Equal(2, saved!.Count);
        var odd = saved.First(s => s.DayOfWeek == 1);
        Assert.Equal(WeekPattern.Odd, odd.WeekPattern);
        Assert.Equal(1, odd.StartWeek);
        Assert.Equal(8, odd.EndWeek);
        var custom = saved.First(s => s.DayOfWeek == 3);
        Assert.Equal(WeekPattern.Custom, custom.WeekPattern);
        Assert.Equal("1,3,5", custom.CustomWeeks);   // 去重 + 排序 + 限定区间内
    }

    [Fact]
    public async Task ImportSchedules_基准周与已有课冲突_抛异常且不入库()
    {
        var (db, courses, user) = await SetupAsync();
        var existing = await TestDb.CreateCourseAsync(db, user.Id, "已有课");
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = existing.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        });
        await db.SaveChangesAsync();
        var target = await TestDb.CreateCourseAsync(db, user.Id, "新课");

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            courses.ImportSchedulesAsync(user.Id, 5, NewWeekImport(target.Id, Mon12Every()), CancellationToken.None));
        Assert.Contains("冲突", ex.Message);
        Assert.Contains("已有课", ex.Message);

        // 冲突时不写入
        Assert.Equal(0, await db.CourseSchedules.CountAsync(s => s.Enrollment.CourseOfferingId == target.Id));
    }

    [Fact]
    public async Task ImportSchedules_新排课在基准周不生效_不冲突()
    {
        var (db, courses, user) = await SetupAsync();
        var existing = await TestDb.CreateCourseAsync(db, user.Id, "已有课");
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = existing.Enrollments.Single().Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 8, WeekPattern = WeekPattern.Every   // 第5周生效
        });
        await db.SaveChangesAsync();
        var target = await TestDb.CreateCourseAsync(db, user.Id, "新课");

        // 新排课 9-16 周，第5周不生效 → 不冲突
        var resp = await courses.ImportSchedulesAsync(user.Id, 5,
            NewWeekImport(target.Id, Mon12Every(9, 16)), CancellationToken.None);

        Assert.NotNull(resp);
        Assert.Equal(1, resp!.ImportedCount);
    }

    [Fact]
    public async Task ImportSchedules_同批录入项互相冲突_抛异常()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "手动课");

        // 周一 1-2 与周一 2-3 在第2节重叠，1-16 每周，第5周都生效
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            courses.ImportSchedulesAsync(user.Id, 5, NewWeekImport(course.Id,
                Mon12Every(),
                new WeekScheduleInput
                {
                    DayOfWeek = 1, StartPeriod = 2, EndPeriod = 3,
                    StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
                }), CancellationToken.None));
        Assert.Contains("同批", ex.Message);
    }

    [Fact]
    public async Task ImportSchedules_自定义周超出区间_抛异常()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "手动课");

        await Assert.ThrowsAsync<DomainException>(() =>
            courses.ImportSchedulesAsync(user.Id, 5, NewWeekImport(course.Id,
                new WeekScheduleInput
                {
                    DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
                    StartWeek = 1, EndWeek = 8, WeekPattern = WeekPattern.Custom,
                    CustomWeeks = "1,20"   // 20 超出 1-8
                }), CancellationToken.None));
    }

    [Fact]
    public async Task ImportSchedules_基准周越界_抛异常()
    {
        var (db, courses, user) = await SetupAsync();
        var course = await TestDb.CreateCourseAsync(db, user.Id, "手动课");

        await Assert.ThrowsAsync<DomainException>(() =>
            courses.ImportSchedulesAsync(user.Id, 0, NewWeekImport(course.Id, Mon12Every()), CancellationToken.None));
        await Assert.ThrowsAsync<DomainException>(() =>
            courses.ImportSchedulesAsync(user.Id, 31, NewWeekImport(course.Id, Mon12Every()), CancellationToken.None));
    }

    [Fact]
    public async Task ImportSchedules_未选课_返回Null()
    {
        var (db, courses, user) = await SetupAsync();
        var other = await TestDb.CreateUserAsync(db, $"other-{Guid.NewGuid():N}@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "别人的课");

        var result = await courses.ImportSchedulesAsync(other.Id, 5,
            NewWeekImport(course.Id, Mon12Every()), CancellationToken.None);

        Assert.Null(result);
    }

}
