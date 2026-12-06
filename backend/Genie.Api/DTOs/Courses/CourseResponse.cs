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
    Guid BoardId);
