using Genie.Api.Data;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Tests;

/// <summary>
/// 每个测试独立使用内存 SQLite（连接保持打开），schema 由模型直接创建。
/// </summary>
public static class TestDb
{
    public static GenieDbContext Create()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<GenieDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new GenieDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    public static async Task<User> CreateUserAsync(GenieDbContext db, string email)
    {
        var user = new User { Email = email, PasswordHash = "test-hash", Nickname = email.Split('@')[0] };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    /// <summary>
    /// 创建共享课程（含板块），并把 userId 加入为活跃选课学生。
    /// </summary>
    public static async Task<CourseOffering> CreateCourseAsync(GenieDbContext db, Guid userId, string name)
    {
        var course = new CourseOffering { Name = name, AcademicYear = "2026-2027", Semester = "1" };
        var board = new CourseBoard { Name = name, CourseOffering = course };
        var enrollment = new Enrollment
        {
            UserId = userId,
            CourseOffering = course,
            Status = EnrollmentStatus.Active,
            Source = EnrollmentSource.Manual
        };
        db.AddRange(course, board, enrollment);
        await db.SaveChangesAsync();
        return course;
    }

    public static CreateCampusEventRequest CourseEventRequest(CampusEventType type, string title,
        Guid courseId, DateTimeOffset? startTime = null, DateTimeOffset? dueTime = null) => new()
    {
        EventType = type,
        Scope = EventScope.Course,
        Title = title,
        StartTime = startTime,
        DueTime = dueTime,
        CourseOfferingId = courseId,
        Priority = 2
    };

    public static async Task<List<ReminderDelivery>> ActiveDeliveriesAsync(GenieDbContext db, Guid eventId)
    {
        return await db.ReminderDeliveries
            .Where(d => d.EventId == eventId
                && (d.Status == ReminderDeliveryStatus.Pending || d.Status == ReminderDeliveryStatus.Scheduled))
            .ToListAsync();
    }
}
