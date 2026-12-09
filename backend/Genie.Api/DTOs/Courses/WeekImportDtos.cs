using Genie.Api.Enums;

namespace Genie.Api.DTOs.Courses;

/// <summary>
/// 手动按周录入排课请求：给已有课程追加一条或多条排课，支持周次区间 / 单双周 / 自定义周。
/// 路径上的 {week} 是当前查看的教学周，仅用作冲突校验基准（见控制器注释）。
/// </summary>
public class WeekImportRequest
{
    public Guid CourseId { get; set; }
    public List<WeekScheduleInput> Schedules { get; set; } = new();
}

/// <summary>一条排课录入项。字段语义对齐 CourseSchedule / IcsScheduleDraft。</summary>
public class WeekScheduleInput
{
    /// <summary>星期：1=周一 … 7=周日。</summary>
    public int DayOfWeek { get; set; }

    /// <summary>起始节次（1-20）。</summary>
    public int StartPeriod { get; set; }

    /// <summary>结束节次（1-20，需 ≥ StartPeriod）。</summary>
    public int EndPeriod { get; set; }

    /// <summary>起始教学周（1-30）。</summary>
    public int StartWeek { get; set; }

    /// <summary>结束教学周（1-30，需 ≥ StartWeek）。</summary>
    public int EndWeek { get; set; }

    /// <summary>周次模式：每周 / 单周 / 双周 / 自定义周。</summary>
    public WeekPattern WeekPattern { get; set; } = WeekPattern.Every;

    /// <summary>WeekPattern=Custom 时必填，逗号分隔的周次（如 "1,3,5"），必须落在 [StartWeek,EndWeek] 内。</summary>
    public string? CustomWeeks { get; set; }

    /// <summary>教室（选填）。</summary>
    public string? Classroom { get; set; }
}

/// <summary>按周录入排课结果。</summary>
public record WeekImportResponse(
    int Week,
    Guid CourseId,
    int ImportedCount,
    IReadOnlyList<CourseScheduleResponse> Schedules);
