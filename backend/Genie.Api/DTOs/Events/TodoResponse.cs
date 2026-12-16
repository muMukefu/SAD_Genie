using Genie.Api.Enums;

namespace Genie.Api.DTOs.Events;

public record TodoResponse(
    Guid Id,
    TodoType Type,
    EventScope Scope,
    string Title,
    string? Description,
    DateTimeOffset? StartTime,
    DateTimeOffset? EndTime,
    DateTimeOffset? DueTime,
    string? Location,
    TodoPriority Priority,
    TodoStatus Status,
    EventSourceType SourceType,
    string? SourceUrl,
    DateTimeOffset? LastVerifiedAt,
    Guid? CourseOfferingId,
    string? CourseName,
    bool IsSubscribed,
    DateTimeOffset UpdatedAt, Guid? LinkedEnrollmentId = null);
