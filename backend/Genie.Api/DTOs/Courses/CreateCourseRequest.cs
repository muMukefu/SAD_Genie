using System.ComponentModel.DataAnnotations;

namespace Genie.Api.DTOs.Courses;

public class CreateCourseRequest
{
    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    public string? Code { get; set; }

    [MaxLength(50)]
    public string? Teacher { get; set; }

    [Required, MaxLength(20)]
    public string AcademicYear { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string Semester { get; set; } = string.Empty;

    /// <summary>首次手动建课时可提供第一教学周的周一，供首页和提醒换算具体日期。</summary>
    public DateOnly? FirstWeekMonday { get; set; }

    /// <summary>
    /// 排课安排：手动建课必须至少一条，与课程信息一起提交（课表按排课渲染，没有排课的课在课表上不可见）。
    /// </summary>
    public List<WeekScheduleInput> Schedules { get; set; } = new();
}
