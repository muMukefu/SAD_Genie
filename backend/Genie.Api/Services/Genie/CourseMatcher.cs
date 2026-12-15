using Genie.Api.Data;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public interface ICourseMatcher
{
    /// <summary>
    /// 从问题中匹配用户已加入的课程：完整名称、课程代码，或课程名前缀
    /// （如"数据库考试"命中《数据库系统》，"系统分析"命中《系统分析与设计》）。
    /// 可能命中多门课程时全部返回，由调用方分别处理。
    /// </summary>
    Task<IReadOnlyList<(Guid Id, string Name)>> MatchAsync(Guid userId, string question,
        CancellationToken cancellationToken);
}

public class CourseMatcher : ICourseMatcher
{
    private readonly GenieDbContext _db;

    public CourseMatcher(GenieDbContext db) => _db = db;

    public async Task<IReadOnlyList<(Guid Id, string Name)>> MatchAsync(Guid userId, string question,
        CancellationToken cancellationToken)
    {
        var enrolled = await _db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.UserId == userId && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active)
            .Select(enrollment => new { enrollment.CourseOffering.Id, Name = enrollment.DisplayName ?? enrollment.CourseOffering.Name, enrollment.CourseOffering.Code })
            .ToListAsync(cancellationToken);

        return enrolled
            .Where(course => CourseMatches(question, course.Name, course.Code))
            .OrderByDescending(course => course.Name.Length)
            .Select(course => (course.Id, course.Name))
            .ToList();
    }

    private static bool CourseMatches(string question, string name, string? code)
    {
        if (name.Length >= 2 && question.Contains(name, StringComparison.OrdinalIgnoreCase))
            return true;
        if (code is { Length: >= 2 } courseCode && question.Contains(courseCode, StringComparison.OrdinalIgnoreCase))
            return true;
        // 名称前缀匹配（至少 2 个字符，避免单字误命中）
        for (var length = name.Length - 1; length >= 2; length--)
        {
            if (question.Contains(name[..length], StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
