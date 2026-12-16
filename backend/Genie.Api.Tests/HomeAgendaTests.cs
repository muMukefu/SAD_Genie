using Genie.Api.Data;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 首页日程：按天分组的课程与待办，课程依赖教学周锚点（第一教学周周一）。
/// </summary>
public class HomeAgendaTests
{
    private const int OffsetMinutes = 480;

    private static async Task<(GenieDbContext Db, HomeService Home, User User)> SetupAsync()
    {
        var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, $"home-{Guid.NewGuid():N}@test.com");
        var home = new HomeService(db, new TodoService(db, new ReminderPlanner(db)));
        return (db, home, user);
    }

    /// <summary>按客户端时区算出的「今天」与本周周一。</summary>
    private static (DateOnly Today, DateOnly Monday, int DayOfWeek) CurrentDay()
    {
        var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(OffsetMinutes));
        var today = DateOnly.FromDateTime(now.DateTime);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        return (today, monday, ((int)today.DayOfWeek + 6) % 7 + 1);
    }

    [Fact]
    public async Task GetAgenda_有教学周锚点_返回今天的课()
    {
        var (db, home, user) = await SetupAsync();
        var (_, monday, dayOfWeek) = CurrentDay();

        var course = await TestDb.CreateCourseAsync(db, user.Id, "高等数学");
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = dayOfWeek, StartPeriod = 3, EndPeriod = 4,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every, Classroom = "A101"
        });
        db.TermCalendars.Add(new TermCalendar
        {
            UserId = user.Id, AcademicYear = "2026-2027", Semester = "1", FirstWeekMonday = monday
        });
        await db.SaveChangesAsync();

        var agenda = await home.GetAgendaAsync(user.Id, OffsetMinutes, 1, null, CancellationToken.None);

        var day = Assert.Single(agenda.Days);
        Assert.Equal(1, agenda.DayCount);
        var lesson = Assert.Single(day.Courses);
        Assert.Equal("高等数学", lesson.CourseName);
        Assert.Equal(1, lesson.Week);            // 今天属于第 1 教学周
        Assert.Equal(3, lesson.StartPeriod);
        Assert.Equal(10, lesson.StartTime.Hour); // 第 3 节 10:00 开始
        Assert.Empty(agenda.MissingCalendars);
    }

    [Fact]
    public async Task GetAgenda_缺教学周锚点_不臆造日期并提示缺失学期()
    {
        var (db, home, user) = await SetupAsync();
        var (_, _, dayOfWeek) = CurrentDay();

        var course = await TestDb.CreateCourseAsync(db, user.Id, "高等数学");
        db.CourseSchedules.Add(new CourseSchedule
        {
            EnrollmentId = course.Enrollments.Single().Id, DayOfWeek = dayOfWeek, StartPeriod = 1, EndPeriod = 2,
            StartWeek = 1, EndWeek = 16, WeekPattern = WeekPattern.Every
        });
        await db.SaveChangesAsync();

        var agenda = await home.GetAgendaAsync(user.Id, OffsetMinutes, 3, null, CancellationToken.None);

        Assert.Equal(3, agenda.Days.Count);
        Assert.All(agenda.Days, day => Assert.Empty(day.Courses));
        Assert.Contains("2026-2027 · 1", agenda.MissingCalendars);
    }

    [Fact]
    public async Task GetAgenda_待办可按类型过滤()
    {
        var (db, home, user) = await SetupAsync();
        var events = new TodoService(db, new ReminderPlanner(db));
        var now = DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromMinutes(OffsetMinutes));
        var due = new DateTimeOffset(now.Year, now.Month, now.Day, 12, 0, 0, now.Offset);

        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Assignment, Scope = EventScope.Personal, Title = "作业A",
            DueTime = due, Priority = TodoPriority.High
        }, CancellationToken.None);
        await events.CreateAsync(user.Id, new CreateTodoRequest
        {
            Type = TodoType.Exam, Scope = EventScope.Personal, Title = "考试B",
            StartTime = due, Priority = TodoPriority.High
        }, CancellationToken.None);

        var all = await home.GetAgendaAsync(user.Id, OffsetMinutes, 1, null, CancellationToken.None);
        var homeworkOnly = await home.GetAgendaAsync(user.Id, OffsetMinutes, 1, TodoType.Assignment, CancellationToken.None);

        Assert.Equal(2, all.Days[0].Todos.Count);
        var filtered = Assert.Single(homeworkOnly.Days[0].Todos);
        Assert.Equal("作业A", filtered.Title);
    }
}
