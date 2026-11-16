using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Genie.Api.Enums;

namespace Genie.Api.Models;

public class CourseSchedule
{
    [Key]
    public Guid Id { get; set; }

    [ForeignKey(nameof(CourseOffering))]
    public Guid CourseOfferingId { get; set; }

    [Range(1, 7)]
    public int DayOfWeek { get; set; }

    [Range(1, 20)]
    public int StartPeriod { get; set; }

    [Range(1, 20)]
    public int EndPeriod { get; set; }

    [Range(1, 30)]
    public int StartWeek { get; set; }

    [Range(1, 30)]
    public int EndWeek { get; set; }

    public WeekPattern WeekPattern { get; set; } = WeekPattern.Every;

    /// <summary>
    /// WeekPattern=Custom 时保存逗号分隔的已校验周次，如 1,3,7。
    /// </summary>
    [MaxLength(100)]
    public string? CustomWeeks { get; set; }

    [MaxLength(100)]
    public string? Classroom { get; set; }

    public CourseOffering CourseOffering { get; set; } = null!;
}
