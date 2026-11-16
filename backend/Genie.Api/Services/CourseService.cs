using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface ICourseService
{
    Task<IReadOnlyList<CourseResponse>> GetMineAsync(Guid userId, CancellationToken cancellationToken);
    Task<CourseResponse> CreateAsync(Guid userId, CreateCourseRequest request, CancellationToken cancellationToken);
    Task<bool> EnrollAsync(Guid userId, Guid courseId, CancellationToken cancellationToken);
    Task<bool> IsEnrolledAsync(Guid userId, Guid courseId, CancellationToken cancellationToken);
}

public class CourseService : ICourseService
{
    private readonly GenieDbContext _db;
    private readonly IReminderPlanner _reminderPlanner;

    public CourseService(GenieDbContext db, IReminderPlanner reminderPlanner)
    {
        _db = db;
        _reminderPlanner = reminderPlanner;
    }

    public async Task<IReadOnlyList<CourseResponse>> GetMineAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await _db.Enrollments
            .AsNoTracking()
            .Where(enrollment => enrollment.UserId == userId && enrollment.Status == EnrollmentStatus.Active)
            .OrderBy(enrollment => enrollment.CourseOffering.Name)
            .Select(enrollment => new CourseResponse(
                enrollment.CourseOffering.Id,
                enrollment.CourseOffering.Name,
                enrollment.CourseOffering.Code,
                enrollment.CourseOffering.Teacher,
                enrollment.CourseOffering.AcademicYear,
                enrollment.CourseOffering.Semester,
                enrollment.CourseOffering.CourseBoard!.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task<CourseResponse> CreateAsync(Guid userId, CreateCourseRequest request, CancellationToken cancellationToken)
    {
        var course = new CourseOffering
        {
            Name = request.Name.Trim(),
            Code = request.Code?.Trim(),
            Teacher = request.Teacher?.Trim(),
            AcademicYear = request.AcademicYear.Trim(),
            Semester = request.Semester.Trim()
        };
        var board = new CourseBoard { Name = course.Name, CourseOffering = course };
        var enrollment = new Enrollment
        {
            UserId = userId,
            CourseOffering = course,
            Status = EnrollmentStatus.Active,
            Source = EnrollmentSource.Manual
        };

        _db.AddRange(course, board, enrollment);
        await _db.SaveChangesAsync(cancellationToken);

        return new CourseResponse(course.Id, course.Name, course.Code, course.Teacher,
            course.AcademicYear, course.Semester, board.Id);
    }

    public async Task<bool> EnrollAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        if (!await _db.CourseOfferings.AnyAsync(course => course.Id == courseId, cancellationToken))
            return false;

        var enrollment = await _db.Enrollments
            .SingleOrDefaultAsync(item => item.UserId == userId && item.CourseOfferingId == courseId, cancellationToken);

        if (enrollment is null)
        {
            _db.Enrollments.Add(new Enrollment
            {
                UserId = userId,
                CourseOfferingId = courseId,
                Status = EnrollmentStatus.Active,
                Source = EnrollmentSource.Manual
            });
        }
        else
        {
            enrollment.Status = EnrollmentStatus.Active;
        }

        await _db.SaveChangesAsync(cancellationToken);

        // 加入课程后，为课程中已有的生效事件生成提醒计划（考试/作业/调课属于全体选课成员）。
        var existingEvents = await _db.CampusEvents
            .Where(campusEvent => campusEvent.CourseOfferingId == courseId
                && campusEvent.Status == CampusEventStatus.Published)
            .ToListAsync(cancellationToken);
        foreach (var campusEvent in existingEvents)
            await _reminderPlanner.RebuildAsync(campusEvent, userId, cancellationToken);

        return true;
    }

    public async Task<bool> IsEnrolledAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        return await _db.Enrollments.AnyAsync(enrollment => enrollment.UserId == userId
            && enrollment.CourseOfferingId == courseId
            && enrollment.Status == EnrollmentStatus.Active, cancellationToken);
    }
}
