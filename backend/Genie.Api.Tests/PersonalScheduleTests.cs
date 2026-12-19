using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.AspNetCore.Http;
using Genie.Api.Common;
using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Services;
using Genie.Api.Services.Ics;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Genie.Api.Tests;

public class PersonalScheduleTests
{
    private static IcsCourseDraft Draft(string code, int day = 3) => new("语音识别", code, "张老师", "2026-2027", "1",
        new[] { new IcsScheduleDraft(day, 7, 8, 1, 3, WeekPattern.Every, null, "B413"),
                new IcsScheduleDraft(day, 7, 8, 5, 16, WeekPattern.Every, null, "B413") }, Array.Empty<string>());

    [Fact]
    public async Task Reimport_RestoresOnlyOwnSlots_AndRemovalOnlyDeletesLinkedTodos()
    {
        await using var db = TestDb.Create();
        var a = (await TestDb.CreateUserAsync(db, "a@example.com")).Id;
        var b = (await TestDb.CreateUserAsync(db, "b@example.com")).Id;
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var todos = new TodoService(db, new ReminderPlanner(db));
        async Task<CourseResponse> Import(Guid user, string code) =>
            (await service.ConfirmIcsImportAsync(user, new IcsImportConfirmRequest
                { Source = "calendar", Courses = new() { Draft(code) } }, default)).Courses.Single();
        var first = await Import(a, "001");
        var second = await Import(b, "001");
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.BoardId, second.BoardId);
        Assert.NotEqual(first.EnrollmentId, second.EnrollmentId);
        var original = (await service.GetScheduleAsync(a, first.Id, default))!.Last();
        Assert.False(await service.DeleteScheduleAsync(b, first.Id, original.Id, default));
        Assert.True(await service.DeleteScheduleAsync(a, first.Id, original.Id, default));
        await Import(b, "001");
        Assert.Single((await service.GetScheduleAsync(a, first.Id, default))!);
        await Import(a, "001");
        Assert.Equal(2, (await service.GetScheduleAsync(a, first.Id, default))!.Count);
        Task<TodoResponse> Add(Guid user, Guid? link) => todos.CreateAsync(user, new CreateTodoRequest
        {
            Scope = EventScope.Personal, LinkedEnrollmentId = link, Title = "复习",
            DueTime = DateTimeOffset.UtcNow.AddDays(4), Type = TodoType.Assignment
        }, default);
        Assert.Equal(404, (await Assert.ThrowsAsync<DomainException>(() => Add(a, second.EnrollmentId))).Status);
        var independent = await Add(a, null);
        var linked = await Add(a, first.EnrollmentId);
        var other = await Add(b, second.EnrollmentId);
        await Import(a, "001");
        Assert.NotNull(await todos.GetAsync(a, linked.Id, default));
        await Import(a, "002");
        Assert.Null(await todos.GetAsync(a, linked.Id, default));
        Assert.Empty(await TestDb.ActiveDeliveriesAsync(db, linked.Id));
        Assert.NotNull(await todos.GetAsync(a, independent.Id, default));
        Assert.NotNull(await todos.GetAsync(b, other.Id, default));
        Assert.Equal(2, (await service.GetScheduleAsync(b, first.Id, default))!.Count);
        Assert.Null(await service.GetScheduleAsync(a, first.Id, default));
    }

    [Fact]
    public async Task Migrations_ProduceUsableSqliteDatabase()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new GenieDbContext(new DbContextOptionsBuilder<GenieDbContext>().UseSqlite(connection).Options);
        await db.Database.MigrateAsync();
        var user = await TestDb.CreateUserAsync(db, "migrate@example.com");
        var service = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        await service.ConfirmIcsImportAsync(user.Id, new IcsImportConfirmRequest
            { Source = "ics", Courses = new() { Draft("001") } }, default);
        Assert.Equal(2, await db.CourseSchedules.CountAsync());
        await using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA foreign_key_check";
        Assert.Null(await check.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Migration_RefusesUnmappedRows_ThenUsesVerifiedOwner()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new GenieDbContext(new DbContextOptionsBuilder<GenieDbContext>().UseSqlite(connection).Options);
        await db.GetService<IMigrator>().MigrateAsync("20261214122803_AddTermCalendar");
        var user = await TestDb.CreateLegacyUserAsync(db, "old@example.com");
        var course = Guid.NewGuid();
        var enrollment = Guid.NewGuid();
        var slot = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO CourseOfferings(Id,Code,Name,AcademicYear,Semester,Status,CreatedAt,UpdatedAt)
            VALUES ({course},'001','课程','2026-2027','1',1,'2026-01-01','2026-01-01');
            INSERT INTO Enrollments(Id,UserId,CourseOfferingId,Status,Source,CreatedAt)
            VALUES ({enrollment},{user.Id},{course},1,0,'2026-01-01');
            INSERT INTO CourseSchedules(Id,CourseOfferingId,DayOfWeek,StartPeriod,EndPeriod,StartWeek,EndWeek,WeekPattern)
            VALUES ({slot},{course},1,1,2,1,16,0);
            """);
        var blocked = await Assert.ThrowsAsync<SqliteException>(() => db.Database.MigrateAsync());
        Assert.Contains("ResolveCourseCodesAndScheduleOwnersFirst", blocked.Message);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            CREATE TABLE IF NOT EXISTS VerifiedScheduleOwners(ScheduleId TEXT PRIMARY KEY, EnrollmentId TEXT NOT NULL);
            INSERT INTO VerifiedScheduleOwners VALUES ({slot},{enrollment});
            """);
        await db.Database.MigrateAsync();
        var actual = await db.CourseSchedules.Include(s => s.Enrollment).SingleAsync();
        Assert.Equal(enrollment, actual.EnrollmentId);
        Assert.True(actual.Enrollment.IsConfirmed);
        Assert.Equal(user.Id, actual.Enrollment.UserId);
    }

    [Fact]
    public async Task TwoDevices_DifferentCourses_StaleTermVersionRejectsSecondWrite()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "devices@example.com");
        var a = await TestDb.CreateCourseAsync(db, user.Id, "A");
        var b = await TestDb.CreateCourseAsync(db, user.Id, "B");
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        http.HttpContext.Request.QueryString = new QueryString("?revision=0&scheduleRevision=0");
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!, http);
        var request = new AddSchedulesRequest { Schedules = new() { new WeekScheduleInput
            { DayOfWeek=3, StartPeriod=1, EndPeriod=2, StartWeek=1, EndWeek=10 } } };
        await courses.AddSchedulesAsync(user.Id, a.Id, request, default);
        var ex = await Assert.ThrowsAsync<DomainException>(() => courses.AddSchedulesAsync(user.Id, b.Id, request, default));
        Assert.Equal(409, ex.Status);
        http.HttpContext.Request.QueryString = new QueryString("?revision=0&scheduleRevision=1");
        var conflict = await Assert.ThrowsAsync<DomainException>(() => courses.AddSchedulesAsync(user.Id, b.Id, request, default));
        Assert.Contains("冲突", conflict.Message);
        Assert.Single(await db.CourseSchedules.ToListAsync());
        http.HttpContext = null;
    }

    [Fact]
    public async Task Todo_UnlinkAndRebind_SurviveBatchWithdrawal()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "links@example.com");
        var original = await TestDb.CreateCourseAsync(db, user.Id, "A");
        var other = await TestDb.CreateCourseAsync(db, user.Id, "B");
        var todos = new TodoService(db, new ReminderPlanner(db));
        var courses = new CourseService(db, new ReminderPlanner(db), new IcsParser(), null!);
        var due = DateTimeOffset.UtcNow.AddDays(3);
        Task<TodoResponse> Add() => todos.CreateAsync(user.Id, new CreateTodoRequest
        {
            Scope = EventScope.Personal, LinkedEnrollmentId = original.Enrollments.Single().Id,
            Title = "复习", DueTime = due, Type = TodoType.Assignment
        }, default);
        var a = await Add();
        var b = await Add();
        var c = await Add();
        UpdateTodoRequest Edit() => new() { Scope = EventScope.Personal, Title = "复习", DueTime = due, Type = TodoType.Assignment };
        var unbind = Edit();
        unbind.LinkedEnrollmentId = null;
        var rebind = Edit();
        rebind.LinkedEnrollmentId = other.Enrollments.Single().Id;
        await todos.UpdateAsync(user.Id, a.Id, unbind, default);
        await todos.UpdateAsync(user.Id, b.Id, rebind, default);
        await todos.UpdateAsync(user.Id, c.Id, Edit(), default);
        await courses.BatchUnenrollAsync(user.Id, new BatchUnenrollRequest { CourseIds = new() { original.Id } }, default);
        Assert.Null((await todos.GetAsync(user.Id, a.Id, default))!.LinkedEnrollmentId);
        Assert.Equal(rebind.LinkedEnrollmentId, (await todos.GetAsync(user.Id, b.Id, default))!.LinkedEnrollmentId);
        Assert.Null(await todos.GetAsync(user.Id, c.Id, default));
    }
}
