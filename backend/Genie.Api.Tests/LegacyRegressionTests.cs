using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Ics;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

public class LegacyRegressionTests
{
    private static readonly TimeSpan Beijing = TimeSpan.FromHours(8);
    private static readonly CancellationToken Ct = CancellationToken.None;
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 1, 6, 23, 0, 0, TimeSpan.Zero);
    }
    private static int Weekday(DateOnly day) => ((int)day.DayOfWeek + 6) % 7 + 1;
    private static DateOnly Tomorrow() => DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(Beijing).DateTime).AddDays(1);
    private static CourseSchedule Slot(CourseOffering course, int day, int firstPeriod, int lastPeriod,
        int firstWeek = 1, int lastWeek = 30, string? room = null) => new()
    {
        EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = day,
        StartPeriod = firstPeriod, EndPeriod = lastPeriod, StartWeek = firstWeek,
        EndWeek = lastWeek, WeekPattern = WeekPattern.Every, Classroom = room
    };

    [Fact]
    public async Task QuietHours_NeverScheduleAssignmentAfterDeadline()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "regression1@test.com");
        user.QuietHoursEnabled = true; user.QuietHoursStartMinute = 22 * 60;
        user.QuietHoursEndMinute = 8 * 60; user.TimezoneOffsetMinutes = 480;
        await db.SaveChangesAsync();
        var due = new DateTimeOffset(2030, 1, 10, 5, 0, 0, Beijing);
        var todo = await new TodoService(db, new ReminderPlanner(db)).CreateAsync(user.Id,
            new CreateTodoRequest { Type = TodoType.Assignment, Scope = EventScope.Personal,
                Title = "凌晨截止作业", DueTime = due }, Ct);
        var deliveries = await TestDb.ActiveDeliveriesAsync(db, todo.Id);
        Assert.NotEmpty(deliveries);
        Assert.All(deliveries, row => Assert.True(row.ScheduledTime < due));
        Assert.Contains(deliveries, row => row.ScheduledTime == new DateTimeOffset(2030, 1, 9, 21, 59, 0, Beijing));
    }

    [Fact]
    public async Task CourseConflict_RecognizesEquivalentSemesterSpellings()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "regression2@test.com");
        var old = await TestDb.CreateCourseAsync(db, user.Id, "旧课");
        old.Semester = "第一学期";
        db.CourseSchedules.Add(Slot(old, 1, 1, 2, 1, 16));
        await db.SaveChangesAsync();
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var error = await Assert.ThrowsAsync<Genie.Api.Common.DomainException>(() => service.CreateAsync(user.Id,
            new CreateCourseRequest { Name = "冲突新课", Code = "REG2", AcademicYear = old.AcademicYear,
                Semester = "1", Schedules = new() { new WeekScheduleInput { DayOfWeek = 1,
                    StartPeriod = 1, EndPeriod = 2, StartWeek = 1, EndWeek = 16 } } }, Ct));
        Assert.Contains("重叠", error.Message);
    }

    [Fact]
    public async Task CourseConflict_DoesNotMixOtherUsersOrSemesters()
    {
        await using var db = TestDb.Create();
        var firstUser = await TestDb.CreateUserAsync(db, "other-user-a@test.com");
        var secondUser = await TestDb.CreateUserAsync(db, "other-user-b@test.com");
        var old = await TestDb.CreateCourseAsync(db, firstUser.Id, "原课程");
        db.CourseSchedules.Add(Slot(old, 1, 1, 2, 1, 16));
        await db.SaveChangesAsync();
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var secondUserCourse = await service.CreateAsync(secondUser.Id,
            new CreateCourseRequest { Name = "另一账号课程", Code = "OTHER-USER", AcademicYear = old.AcademicYear,
                Semester = "第一学期", Schedules = new() { new WeekScheduleInput { DayOfWeek = 1,
                    StartPeriod = 1, EndPeriod = 2, StartWeek = 1, EndWeek = 16 } } }, Ct);
        var otherTermCourse = await service.CreateAsync(firstUser.Id,
            new CreateCourseRequest { Name = "另一学期课程", Code = "OTHER-TERM", AcademicYear = old.AcademicYear,
                Semester = "2", Schedules = new() { new WeekScheduleInput { DayOfWeek = 1,
                    StartPeriod = 1, EndPeriod = 2, StartWeek = 1, EndWeek = 16 } } }, Ct);
        Assert.NotNull(secondUserCourse);
        Assert.NotNull(otherTermCourse);
    }

    [Fact]
    public async Task IcsImport_RecognizesLegacySemesterConflict()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "import-conflict@test.com");
        var old = await TestDb.CreateCourseAsync(db, user.Id, "旧导入课");
        old.Semester = "第一学期";
        db.CourseSchedules.Add(Slot(old, 1, 1, 2, 1, 16));
        await db.SaveChangesAsync();
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var request = new IcsImportConfirmRequest { Source = "test.ics", Courses = new()
        {
            new IcsCourseDraft("新导入课", "REG-IMPORT", null, old.AcademicYear, "1",
                new[] { new IcsScheduleDraft(1, 1, 2, 1, 16, WeekPattern.Every, null, "B101") },
                Array.Empty<string>())
        } };
        var error = await Assert.ThrowsAsync<Genie.Api.Common.DomainException>(() =>
            service.ConfirmIcsImportAsync(user.Id, request, Ct));
        Assert.Contains("重叠", error.Message);
    }

    [Fact]
    public async Task ClassReminders_RecognizeEquivalentSemesterSpellings()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "regression3@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "提醒课");
        course.Semester = "第一学期";
        user.ClassRemindersEnabled = true; user.ReminderAcademicYear = course.AcademicYear;
        user.ReminderSemester = "1"; user.FirstWeekMonday = null;
        user.ClassReminderOffsetMinutes = 15; user.ClassReminderChannel = ReminderChannel.InApp;
        db.TermCalendars.Add(new TermCalendar { UserId = user.Id, AcademicYear = course.AcademicYear,
            Semester = "第一学期", FirstWeekMonday = new DateOnly(2030, 1, 7) });
        db.CourseSchedules.Add(Slot(course, 1, 1, 2, 1, 3));
        await db.SaveChangesAsync();
        var planner = new ClassReminderPlanner(db, new FixedClock());
        await planner.SyncAsync(user.Id, Ct);
        await planner.SyncAsync(user.Id, Ct);
        Assert.Equal(3, await db.ClassReminderDeliveries.CountAsync());
    }

    [Fact]
    public async Task HomeAgenda_RecognizesEquivalentSemesterSpellings()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "regression4@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "首页课");
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(Beijing).DateTime);
        db.CourseSchedules.Add(Slot(course, Weekday(today), 1, 2));
        db.TermCalendars.Add(new TermCalendar { UserId = user.Id, AcademicYear = course.AcademicYear,
            Semester = "第一学期", FirstWeekMonday = today.AddDays(1 - Weekday(today)) });
        await db.SaveChangesAsync();
        var home = new HomeService(db, new TodoService(db, new ReminderPlanner(db)));
        var agenda = await home.GetAgendaAsync(user.Id, 480, 1, null, Ct);
        Assert.Contains(agenda.Days.SelectMany(day => day.Courses), lesson => lesson.CourseName == "首页课");
        Assert.Empty(agenda.MissingCalendars);
    }

    [Fact]
    public async Task HomeAgenda_ConflictingEquivalentCalendarsDoNotPickOneArbitrarily()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "calendar-conflict@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "待核对课程");
        var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(Beijing).DateTime);
        var monday = today.AddDays(1 - Weekday(today));
        db.CourseSchedules.Add(Slot(course, Weekday(today), 1, 2));
        db.TermCalendars.AddRange(
            new TermCalendar { UserId = user.Id, AcademicYear = course.AcademicYear,
                Semester = "1", FirstWeekMonday = monday },
            new TermCalendar { UserId = user.Id, AcademicYear = course.AcademicYear,
                Semester = "第一学期", FirstWeekMonday = monday.AddDays(-7) });
        await db.SaveChangesAsync();
        var home = new HomeService(db, new TodoService(db, new ReminderPlanner(db)));
        var agenda = await home.GetAgendaAsync(user.Id, 480, 1, null, Ct);
        Assert.Empty(agenda.Days.SelectMany(day => day.Courses));
        Assert.NotEmpty(agenda.MissingCalendars);
    }

    [Fact]
    public async Task NextClass_ReturnsOnlyEarliestFutureLesson()
    {
        var (db, genie, _) = GenieTestFactory.Create();
        await using var cleanup = db;
        var user = await TestDb.CreateUserAsync(db, "regression5@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "下一节测试课");
        var tomorrow = Tomorrow();
        db.CourseSchedules.AddRange(Slot(course, Weekday(tomorrow), 1, 2, room: "早课教室"),
            Slot(course, Weekday(tomorrow), 7, 8, room: "晚课教室"));
        db.TermCalendars.Add(new TermCalendar { UserId = user.Id, AcademicYear = course.AcademicYear,
            Semester = course.Semester, FirstWeekMonday = tomorrow.AddDays(1 - Weekday(tomorrow)) });
        await db.SaveChangesAsync();
        var answer = (await genie.QueryAsync(user.Id, "明天下节课是什么", 480, Ct)).Answer;
        Assert.Contains("早课教室", answer);
        Assert.DoesNotContain("晚课教室", answer);
    }

    [Fact]
    public async Task NextClass_WithoutCalendarExplainsWhyItCannotChoose()
    {
        var (db, genie, _) = GenieTestFactory.Create();
        await using var cleanup = db;
        var user = await TestDb.CreateUserAsync(db, "no-calendar@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "未导入校历课程");
        db.CourseSchedules.Add(Slot(course, Weekday(Tomorrow()), 1, 2));
        await db.SaveChangesAsync();
        var answer = (await genie.QueryAsync(user.Id, "明天下节课是什么", 480, Ct)).Answer;
        Assert.Contains("缺少学期起始日期", answer);
    }

    [Fact]
    public async Task MorningTimetable_ExcludesAfternoonLesson()
    {
        var (db, genie, _) = GenieTestFactory.Create();
        await using var cleanup = db;
        var user = await TestDb.CreateUserAsync(db, "regression6@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "时段测试课");
        var tomorrow = Tomorrow();
        db.CourseSchedules.AddRange(Slot(course, Weekday(tomorrow), 1, 2, room: "上午教室"),
            Slot(course, Weekday(tomorrow), 7, 8, room: "下午教室"));
        await db.SaveChangesAsync();
        var answer = (await genie.QueryAsync(user.Id, "明天上午有什么课", 480, Ct)).Answer;
        Assert.Contains("上午教室", answer);
        Assert.DoesNotContain("下午教室", answer);
    }

    [Fact]
    public async Task AfternoonAndEveningTimetable_UsePeriodStartTime()
    {
        var (db, genie, _) = GenieTestFactory.Create();
        await using var cleanup = db;
        var user = await TestDb.CreateUserAsync(db, "time-bands@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "分时段课程");
        var day = Weekday(Tomorrow());
        db.CourseSchedules.AddRange(Slot(course, day, 1, 2, room: "上午室"),
            Slot(course, day, 7, 8, room: "下午室"),
            Slot(course, day, 9, 10, room: "晚上室"));
        await db.SaveChangesAsync();
        var afternoon = (await genie.QueryAsync(user.Id, "明天下午有什么课", 480, Ct)).Answer;
        var evening = (await genie.QueryAsync(user.Id, "明天晚上有什么课", 480, Ct)).Answer;
        Assert.Contains("下午室", afternoon);
        Assert.DoesNotContain("上午室", afternoon);
        Assert.DoesNotContain("晚上室", afternoon);
        Assert.Contains("晚上室", evening);
        Assert.DoesNotContain("下午室", evening);
    }

    [Fact]
    public async Task LectureDate_ExcludesEarlierLecture()
    {
        var (db, genie, _) = GenieTestFactory.Create();
        await using var cleanup = db;
        var user = await TestDb.CreateUserAsync(db, "regression7@test.com");
        var todos = new TodoService(db, new ReminderPlanner(db));
        foreach (var day in new[] { 9, 10 })
            await todos.CreateAsync(user.Id, new CreateTodoRequest { Type = TodoType.Lecture,
                Scope = EventScope.Personal, Title = $"一月{day}日讲座",
                StartTime = new DateTimeOffset(2030, 1, day, 14, 0, 0, Beijing) }, Ct);
        var answer = (await genie.QueryAsync(user.Id, "2030年1月10日有哪些讲座", 480, Ct)).Answer;
        Assert.Contains("一月10日讲座", answer);
        Assert.DoesNotContain("一月9日讲座", answer);
    }

    [Fact]
    public async Task MultipleTeachingWeeks_BothAppearWithTheirRooms()
    {
        var (db, genie, _) = GenieTestFactory.Create();
        await using var cleanup = db;
        var user = await TestDb.CreateUserAsync(db, "regression8@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "跨周测试课");
        db.CourseSchedules.AddRange(Slot(course, 3, 1, 2, 2, 2, "A102"),
            Slot(course, 3, 1, 2, 3, 3, "A103"));
        await db.SaveChangesAsync();
        var answer = (await genie.QueryAsync(user.Id, "第2教学周和第3教学周周三有什么课", 480, Ct)).Answer;
        Assert.Contains("第 2 教学周周三", answer);
        Assert.Contains("A102", answer);
        Assert.Contains("第 3 教学周周三", answer);
        Assert.Contains("A103", answer);
    }

    [Fact]
    public async Task MultipleTeachingWeeks_PairEachWeekWithItsOwnWeekday()
    {
        var (db, genie, _) = GenieTestFactory.Create();
        await using var cleanup = db;
        var user = await TestDb.CreateUserAsync(db, "week-pairs@test.com");
        var course = await TestDb.CreateCourseAsync(db, user.Id, "周次配对课程");
        db.CourseSchedules.AddRange(
            Slot(course, 3, 1, 2, 2, 2, "第2周周三"),
            Slot(course, 5, 1, 2, 2, 2, "不应出现的第2周周五"),
            Slot(course, 3, 1, 2, 3, 3, "不应出现的第3周周三"),
            Slot(course, 5, 1, 2, 3, 3, "第3周周五"));
        await db.SaveChangesAsync();
        var answer = (await genie.QueryAsync(user.Id,
            "第2教学周周三和第3教学周周五有什么课", 480, Ct)).Answer;
        Assert.Contains("第2周周三", answer);
        Assert.Contains("第3周周五", answer);
        Assert.DoesNotContain("不应出现", answer);
    }
}
