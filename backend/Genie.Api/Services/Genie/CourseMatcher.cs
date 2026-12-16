using Genie.Api.Data;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public interface ICourseMatcher
{
    /// <summary>
    /// 从问题中匹配用户已加入的课程：完整名称、课程代码、课程名前缀或常见简称
    /// （如"数据库考试"命中《数据库系统》，"高数考试"命中《高等数学》）。
    /// 可能命中多门课程时全部返回，由调用方决定是否要求用户澄清。
    /// </summary>
    Task<IReadOnlyList<(Guid Id, string Name)>> MatchAsync(Guid userId, string question,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CourseMention>> FindMentionsAsync(Guid userId, string question,
        CancellationToken cancellationToken);

    /// <summary>当前用户已加入的课程（按名称排序），用于无法识别课程时反问。</summary>
    Task<IReadOnlyList<(Guid Id, string Name)>> GetEnrolledAsync(Guid userId, CancellationToken cancellationToken);
}

public record CourseMention(int Start, int Length, IReadOnlyList<(Guid Id, string Name)> Courses);

public class CourseMatcher : ICourseMatcher
{
    /// <summary>
    /// 学生口语简称 → 课程全名片段。没有别名表时"高数考试"匹配不到《高等数学》，
    /// 调用方就会退化成"列出所有课程的考试"。
    /// </summary>
    private static readonly (string Alias, string FullName)[] Aliases =
    {
        ("高数", "高等数学"),
        ("线代", "线性代数"),
        ("大物", "大学物理"),
        ("概统", "概率"),
        ("离散", "离散数学"),
        ("数构", "数据结构"),
        ("计网", "计算机网络"),
        ("软工", "软件工程"),
        ("大英", "大学英语")
    };

    private readonly GenieDbContext _db;

    public CourseMatcher(GenieDbContext db) => _db = db;

    public async Task<IReadOnlyList<(Guid Id, string Name)>> MatchAsync(Guid userId, string question,
        CancellationToken cancellationToken)
    {
        var mentions = await FindMentionsAsync(userId, question, cancellationToken);
        return mentions.SelectMany(mention => mention.Courses).DistinctBy(course => course.Id)
            .OrderByDescending(course => course.Name.Length)
            .ToList();
    }

    public async Task<IReadOnlyList<CourseMention>> FindMentionsAsync(Guid userId, string question,
        CancellationToken cancellationToken)
    {
        var enrolled = await EnrolledCoursesAsync(userId, cancellationToken);
        var candidates = enrolled.SelectMany(course => FindCandidates(question, course));
        var mentions = new List<CourseMention>();
        // 全名和代码优先。重叠的短简称被覆盖，句子其他位置的简称或前缀仍可独立命中。
        foreach (var match in candidates.GroupBy(candidate => (candidate.Start, candidate.Length, candidate.Priority))
                     .OrderByDescending(group => group.Key.Priority).ThenByDescending(group => group.Key.Length))
        {
            var (start, length, _) = match.Key;
            if (mentions.Any(mention => start < mention.Start + mention.Length && mention.Start < start + length))
                continue;
            mentions.Add(new CourseMention(start, length,
                match.Select(candidate => (candidate.Course.Id, candidate.Course.Name))
                    .Distinct().OrderBy(course => course.Name).ToList()));
        }
        var ordered = mentions.OrderBy(mention => mention.Start).ToList();
        var codes = enrolled.Where(course => !string.IsNullOrWhiteSpace(course.Code))
            .ToDictionary(course => course.Id, course => course.Code!);
        // 相邻的名称与课程代码限定同一门课。用交集消歧，保留由“和”等连接的独立课程。
        for (var index = ordered.Count - 1; index > 0; index--)
        {
            var left = ordered[index - 1];
            var right = ordered[index];
            var gap = question[(left.Start + left.Length)..right.Start].Trim();
            if (gap is not ("" or "（" or "(" or "课程代码" or "代码")) continue;
            if (!IsCode(left) && !IsCode(right)) continue;
            var common = left.Courses.Intersect(right.Courses).ToList();
            if (common.Count == 0) continue;
            ordered[index - 1] = new CourseMention(left.Start, right.Start + right.Length - left.Start, common);
            ordered.RemoveAt(index);
        }
        return ordered;

        bool IsCode(CourseMention mention) => mention.Courses.Any(course =>
            codes.TryGetValue(course.Id, out var code)
            && question.AsSpan(mention.Start, mention.Length).Equals(code, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<IReadOnlyList<(Guid Id, string Name)>> GetEnrolledAsync(Guid userId,
        CancellationToken cancellationToken)
    {
        return (await EnrolledCoursesAsync(userId, cancellationToken))
            .OrderBy(course => course.Name)
            .Select(course => (course.Id, course.Name))
            .ToList();
    }

    private async Task<List<EnrolledCourse>> EnrolledCoursesAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await _db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.UserId == userId && enrollment.IsConfirmed
                && enrollment.Status == EnrollmentStatus.Active)
            .Select(enrollment => new EnrolledCourse(
                enrollment.CourseOffering.Id,
                enrollment.DisplayName ?? enrollment.CourseOffering.Name,
                enrollment.CourseOffering.Name,
                enrollment.CourseOffering.Code))
            .ToListAsync(cancellationToken);
    }

    private static IEnumerable<Candidate> FindCandidates(string question, EnrolledCourse course)
    {
        foreach (var match in FindName(question, course.Name, course))
            yield return match;
        if (course.Name != course.OfficialName)
            foreach (var match in FindName(question, course.OfficialName, course))
                yield return match;
        if (course.Code is { Length: >= 2 } code)
            foreach (var match in FindText(question, code, course, 3))
                yield return match;
    }

    private static IEnumerable<Candidate> FindName(string question, string name, EnrolledCourse course)
    {
        foreach (var match in FindText(question, name, course, 3))
            yield return match;
        foreach (var (alias, fullName) in Aliases)
        {
            var nameIndex = name.IndexOf(fullName, StringComparison.OrdinalIgnoreCase);
            if (nameIndex < 0) continue;
            foreach (var match in FindText(question, alias, course, 2))
                yield return match;
            var suffix = name[(nameIndex + fullName.Length)..].Trim();
            if (suffix.Length > 0)
                foreach (var match in FindText(question, alias + suffix, course, 2))
                    yield return match;
        }

        for (var length = name.Length - 1; length >= 2; length--)
            foreach (var match in FindText(question, name[..length], course, 1))
                yield return match;
    }

    private static IEnumerable<Candidate> FindText(string question, string text, EnrolledCourse course, int priority)
    {
        if (text.Length < 2) yield break;
        for (var start = question.IndexOf(text, StringComparison.OrdinalIgnoreCase); start >= 0;
             start = question.IndexOf(text, start + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = start + text.Length;
            if (start > 0 && char.IsAsciiLetterOrDigit(question[start - 1]) && char.IsAsciiLetterOrDigit(text[0]))
                continue;
            if (end < question.Length && char.IsAsciiLetterOrDigit(question[end]))
            {
                var remainder = question.AsSpan(end);
                if (!remainder.StartsWith("ddl", StringComparison.OrdinalIgnoreCase)
                    && !remainder.StartsWith("deadline", StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            yield return new Candidate(start, text.Length, priority, course);
        }
    }

    private sealed record Candidate(int Start, int Length, int Priority, EnrolledCourse Course);
    private sealed record EnrolledCourse(Guid Id, string Name, string OfficialName, string? Code);
}
