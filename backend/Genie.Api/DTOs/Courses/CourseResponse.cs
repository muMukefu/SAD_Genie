namespace Genie.Api.DTOs.Courses;

public record CourseResponse(
    Guid Id,
    string Name,
    string? Code,
    string? Teacher,
    string AcademicYear,
    string Semester,
    Guid BoardId);
