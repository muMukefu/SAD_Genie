using Genie.Api.Enums;

namespace Genie.Api.DTOs.Events;

public record CampusEventResponse(
    Guid Id,
    CampusEventType EventType,
    EventScope Scope,
    string Title,
    string? Description,
    DateTimeOffset? StartTime,
    DateTimeOffset? EndTime,
    DateTimeOffset? DueTime,
    string? Location,
    int Priority,
    CampusEventStatus Status,
    EventSourceType SourceType,
    string? SourceUrl,
    DateTimeOffset? LastVerifiedAt,
    Guid? CourseOfferingId,
    string? CourseName,
    bool IsSubscribed,
    DateTimeOffset UpdatedAt);
