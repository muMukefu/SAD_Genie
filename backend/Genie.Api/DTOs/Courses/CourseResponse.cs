using Genie.Api.Enums;

namespace Genie.Api.DTOs.Courses;

public record CourseResponse(
    Guid Id,
    string Name,
    string? Code,
    string? Teacher,
    string AcademicYear,
    string Semester,
    CourseStatus Status,
    Guid BoardId,
    Guid EnrollmentId = default,
    int Revision = 0,
    long ScheduleRevision = 0,
    string? OfficialName = null,
    string? OfficialTeacher = null,
    string[]? LinkedTodos = null,
    string? ScheduledTeachers = null);
