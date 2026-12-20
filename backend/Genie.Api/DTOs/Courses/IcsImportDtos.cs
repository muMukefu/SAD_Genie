using Genie.Api.Enums;

namespace Genie.Api.DTOs.Courses;

/// <summary>
/// 一个课表时间槽草稿（从 .ics 离散事件聚合还原而来）。
/// </summary>
public record IcsScheduleDraft(
    int DayOfWeek,
    int StartPeriod,
    int EndPeriod,
    int StartWeek,
    int EndWeek,
    WeekPattern WeekPattern,
    string? CustomWeeks,
    string? Classroom,
    string? Teacher = null);

/// <summary>
/// 一门课程的导入草稿（预览用，不入库）。Conflicts 为与用户已有课表的冲突描述。
/// </summary>
public record IcsCourseDraft(
    string Name,
    string? Code,
    string? Teacher,
    string AcademicYear,
    string Semester,
    IReadOnlyList<IcsScheduleDraft> Schedules,
    IReadOnlyList<string> Conflicts);

/// <summary>
/// ICS 解析预览结果：不入库，返回给前端逐条勾选/编辑。
/// </summary>
public record IcsImportPreviewResponse(
    string Source,
    string AcademicYear,
    string Semester,
    DateOnly? FirstWeekMonday,
    IReadOnlyList<IcsCourseDraft> Courses,
    int ConflictsCount, Guid Token = default);

public record ImportPlan(Guid Token, List<string> Changes);

/// <summary>
/// 确认导入请求：前端把（可能编辑过的）课程草稿传回，后端写入 DB。
/// </summary>
public class IcsImportConfirmRequest
{
    public Guid Token { get; set; }
    public string? SourceKey { get; set; }
    public string Source { get; set; } = string.Empty;
    public List<IcsCourseDraft> Courses { get; set; } = new();

    /// <summary>
    /// 第一教学周周一（预览接口已返回，前端确认时回传）。
    /// 课表只有「周几 + 第几周」，要换算具体日期必须靠它；导入时随课程一起落库。
    /// </summary>
    public DateOnly? FirstWeekMonday { get; set; }
}

/// <summary>某学期的教学周锚点：第一教学周周一（用于把周次换算成具体日期）。</summary>
public record TermCalendarResponse(string AcademicYear, string Semester, DateOnly FirstWeekMonday);

public record IcsImportConfirmResponse(int ImportedCount, IReadOnlyList<CourseResponse> Courses);

/// <summary>
/// 学号 + IAM 密码一键抓取请求（密码仅内存使用，不落盘、不入日志）。
/// 只暴露学号/密码/学期名，学期数字 ID（calendarId）由后台按 termName 自动匹配，对用户不可见。
/// </summary>
public class UrpFetchRequest
{
    public string StudentId { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    /// <summary>可选：按学期名指定（如"2026-2027学年第1学期"，来自 import/fetch/terms 下拉），后台自动匹配对应数字。为空则默认当前学期。</summary>
    public string? TermName { get; set; }
}

/// <summary>可选学期项（前端下拉框用）。IsCurrent 标记当前在读学期。</summary>
public record UrpTermOption(int CalendarId, string Name, int Year, int Term, bool IsCurrent);

public record UrpTermListResponse(IReadOnlyList<UrpTermOption> Terms);

public record ImportHistoryItemResponse(
    Guid Id,
    string Source,
    ImportStatus Status,
    string? Detail,
    int ImportedCount,
    DateTime CreatedAt);
