namespace Genie.Api.DTOs.Courses;

/// <summary>
/// 给已有课程追加排课的请求：一次可提交多条，做全周冲突校验（不再需要「冲突校验基准周」）。
/// </summary>
public class AddSchedulesRequest
{
    public List<WeekScheduleInput> Schedules { get; set; } = new();
}
