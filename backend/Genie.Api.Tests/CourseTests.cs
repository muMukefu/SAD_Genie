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
            CourseOfferingId = existing.Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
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
        var schedule = Assert.Single(await db.CourseSchedules.Where(s => s.CourseOfferingId == course.Id).ToListAsync());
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
        await TestDb.CreateCourseAsync(db, user.Id, "导入课");   // 已存在同名课

        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var draft = new IcsCourseDraft("导入课", null, null, "2026-2027", "1",
            Array.Empty<IcsScheduleDraft>(), Array.Empty<string>());
        await courses.ConfirmIcsImportAsync(user.Id,
            new IcsImportConfirmRequest { Source = "x.ics", Courses = new() { draft } }, default);

        Assert.Equal(1, await db.CourseOfferings.CountAsync(c => c.Name == "导入课"));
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
            CourseOfferingId = existing.Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        });
        await db.SaveChangesAsync();
        var target = await TestDb.CreateCourseAsync(db, user.Id, "新课");

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            courses.ImportSchedulesAsync(user.Id, 5, NewWeekImport(target.Id, Mon12Every()), CancellationToken.None));
        Assert.Contains("冲突", ex.Message);
        Assert.Contains("已有课", ex.Message);

        // 冲突时不写入
        Assert.Equal(0, await db.CourseSchedules.CountAsync(s => s.CourseOfferingId == target.Id));
    }

    [Fact]
    public async Task ImportSchedules_新排课在基准周不生效_不冲突()
    {
        var (db, courses, user) = await SetupAsync();
        var existing = await TestDb.CreateCourseAsync(db, user.Id, "已有课");
        db.CourseSchedules.Add(new CourseSchedule
        {
            CourseOfferingId = existing.Id, DayOfWeek = 1, StartPeriod = 1, EndPeriod = 2,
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
