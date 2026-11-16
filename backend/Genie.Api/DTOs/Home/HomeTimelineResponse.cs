using Genie.Api.DTOs.Events;

namespace Genie.Api.DTOs.Home;

/// <summary>
/// 首页聚合：今天需要关注、即将发生、下一节课（按节次，时间映射由前端节次表完成）。
/// </summary>
public record HomeTimelineResponse(
    IReadOnlyList<CampusEventResponse> Today,
    IReadOnlyList<CampusEventResponse> Upcoming,
    NextClassResponse? NextClass);

public record NextClassResponse(
    Guid CourseOfferingId,
    string CourseName,
    int DayOfWeek,
    int StartPeriod,
    int EndPeriod,
    string? Classroom,
    string Note);
