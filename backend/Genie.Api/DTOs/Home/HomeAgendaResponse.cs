using Genie.Api.DTOs.Events;

namespace Genie.Api.DTOs.Home;

/// <summary>
/// 首页日程：按天分组的「课程」与「待办」，供前端做课程/待办两个模块与 1/3/7 天筛选。
/// 课程要换算成具体日期必须先有教学周锚点（第一教学周周一），缺失的学期会在
/// <paramref name="MissingCalendars"/> 中列出，前端可提示用户先导入课表。
/// </summary>
public record HomeAgendaResponse(
    DateOnly From,
    DateOnly To,
    int DayCount,
    IReadOnlyList<AgendaDayResponse> Days,
    IReadOnlyList<string> MissingCalendars);

/// <summary>某一天的日程：当天课程（按节次排序）与当天到期的待办（按时间排序）。</summary>
public record AgendaDayResponse(
    DateOnly Date,
    int DayOfWeek,
    IReadOnlyList<AgendaClassResponse> Courses,
    IReadOnlyList<TodoResponse> Todos);

/// <summary>某天的一节课（周次已按锚点换算成具体日期）。</summary>
public record AgendaClassResponse(
    Guid CourseId,
    Guid ScheduleId,
    string CourseName,
    string? Teacher,
    string? Classroom,
    int DayOfWeek,
    int StartPeriod,
    int EndPeriod,
    int Week,
    DateTimeOffset StartTime,
    DateTimeOffset EndTime);
