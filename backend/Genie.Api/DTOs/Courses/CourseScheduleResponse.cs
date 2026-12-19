using Genie.Api.Enums;

namespace Genie.Api.DTOs.Courses;

/// <summary>
/// 课程排课（课表网格的一行）。前端按 DayOfWeek + StartPeriod 定位到周视图单元格。
/// </summary>
public record CourseScheduleResponse(
    Guid Id,
    int DayOfWeek,
    int StartPeriod,
    int EndPeriod,
    int StartWeek,
    int EndWeek,
    WeekPattern WeekPattern,
    string? CustomWeeks,
    string? Classroom,
    string? Teacher = null);
