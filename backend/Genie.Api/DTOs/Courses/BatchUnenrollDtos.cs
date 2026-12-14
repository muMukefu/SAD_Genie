namespace Genie.Api.DTOs.Courses;

/// <summary>批量退课请求：选中多门课程后一次退掉（课表导入后可一键清空）。</summary>
public class BatchUnenrollRequest
{
    public List<Guid> CourseIds { get; set; } = new();
}

/// <summary>
/// 批量退课结果：<paramref name="RequestedCount"/> 为提交数量（含重复），
/// <paramref name="DistinctCount"/> 为去重后数量，<paramref name="DeletedCount"/> 为实际退课成功数量。
/// </summary>
public record BatchUnenrollResponse(int RequestedCount, int DistinctCount, int DeletedCount);
