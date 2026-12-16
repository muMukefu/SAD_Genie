using System.ComponentModel.DataAnnotations;
using Genie.Api.Enums;

namespace Genie.Api.DTOs.Events;

public class UpdateTodoRequest : IValidatableObject
{
    private Guid? _linkedEnrollmentId;
    [System.Text.Json.Serialization.JsonIgnore] public bool HasLinkedEnrollmentId { get; private set; }
    public Guid? LinkedEnrollmentId { get => _linkedEnrollmentId; set { _linkedEnrollmentId = value; HasLinkedEnrollmentId = true; } }
    public TodoType Type { get; set; }
    public EventScope Scope { get; set; }

    [Required, MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(4000)]
    public string? Description { get; set; }

    public DateTimeOffset? StartTime { get; set; }
    public DateTimeOffset? EndTime { get; set; }
    public DateTimeOffset? DueTime { get; set; }

    [MaxLength(200)]
    public string? Location { get; set; }

    public TodoPriority Priority { get; set; } = TodoPriority.Medium;

    public Guid? CourseOfferingId { get; set; }
    public EventSourceType SourceType { get; set; } = EventSourceType.Manual;

    [MaxLength(500)]
    public string? SourceUrl { get; set; }

    public TodoStatus Status { get; set; } = TodoStatus.Published;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (StartTime is null && DueTime is null)
            yield return new ValidationResult("开始时间和截止时间至少填写一个", new[] { nameof(StartTime), nameof(DueTime) });
        if (EndTime is not null && StartTime is not null && EndTime < StartTime)
            yield return new ValidationResult("结束时间不能早于开始时间", new[] { nameof(EndTime) });
        if (Scope == EventScope.Course && CourseOfferingId is null)
            yield return new ValidationResult("课程事件必须关联课程", new[] { nameof(CourseOfferingId) });
    }
}
