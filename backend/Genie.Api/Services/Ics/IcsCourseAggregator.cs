using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;

namespace Genie.Api.Services.Ics;

/// <summary>
/// 一条离散上课事件（已解析出周几/节次/周次），由 .ics 解析或教务抓取产出，
/// 再交给 <see cref="Aggregate"/> 聚合成课程+时间槽草稿。
/// </summary>
internal record ParsedEvent(
    string Name, string? Code, string? Teacher, string? Location,
    int DayOfWeek, int StartPeriod, int EndPeriod, int? Week);

/// <summary>
/// 把离散上课事件聚合成「课程 → 多个时间槽」草稿。
/// IcsParser（.ics 文件）与 ScheduleFetcher（学号密码抓取）共用此逻辑。
/// </summary>
public static class IcsCourseAggregator
{
    /// <summary>
    /// 有课程号时只按号识别课程。缺号时保留名称和教师的区别，待用户补号。
    /// </summary>
    internal static List<IcsCourseDraft> Aggregate(List<ParsedEvent> events, string academicYear, string semester)
    {
        var ay = string.IsNullOrEmpty(academicYear) ? "未知" : academicYear;
        var sm = string.IsNullOrEmpty(semester) ? "1" : semester;

        return events
            .GroupBy(e => string.IsNullOrWhiteSpace(e.Code)
                ? (Code: (string?)null, Name: e.Name.Trim(), Teacher: e.Teacher?.Trim() ?? "")
                : (Code: e.Code.Trim(), Name: "", Teacher: ""))
            .Select(courseGroup =>
            {
                var teachers = MergeTeachers(courseGroup.OrderBy(e => e.Week).Select(e => e.Teacher));
                // 同一课次合授只生成一条记录。再按任课教师合并周次，保留轮换与停课。
                var schedules = courseGroup
                    .GroupBy(e => (e.Week, e.DayOfWeek, e.StartPeriod, e.EndPeriod, Location: e.Location?.Trim()))
                    .Select(g => g.First() with { Teacher = MergeTeachers(g.Select(e => e.Teacher)), Location = g.Key.Location })
                    .GroupBy(e => (e.DayOfWeek, e.StartPeriod, e.EndPeriod, e.Location, e.Teacher))
                    .OrderBy(g => g.Key.DayOfWeek)
                    .ThenBy(g => g.Key.StartPeriod)
                    .ThenBy(g => g.Min(e => e.Week))
                    .Select(sg =>
                    {
                        var weeks = sg.Where(e => e.Week.HasValue)
                                      .Select(e => e.Week!.Value)
                                      .Distinct()
                                      .OrderBy(w => w)
                                      .ToList();
                        int startWeek = weeks.Count > 0 ? weeks[0] : 1;
                        int endWeek = weeks.Count > 0 ? weeks[^1] : Math.Max(1, sg.Count());
                        var (pattern, customWeeks) = ClassifyWeekPattern(weeks, startWeek, endWeek);
                        return new IcsScheduleDraft(
                            sg.Key.DayOfWeek, sg.Key.StartPeriod, sg.Key.EndPeriod,
                            startWeek, endWeek, pattern, customWeeks, sg.Key.Location, sg.Key.Teacher);
                    })
                    .ToList();

                return new IcsCourseDraft(
                    courseGroup.First().Name.Trim(),
                    courseGroup.Key.Code,
                    teachers,
                    ay, sm, schedules, Array.Empty<string>());
            })
            .OrderBy(c => c.Name, StringComparer.Ordinal)
            .ToList();
    }

    // 按首次授课顺序保留教师，兼容教务同时返回教师名单和分段任课人的情况。
    internal static string? MergeTeachers(IEnumerable<string?> teachers)
    {
        var names = teachers.SelectMany(t => (t ?? "").Split([',', '，', '、', '/'],
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).Distinct();
        var result = string.Join(", ", names);
        return result.Length == 0 ? null : result;
    }

    /// <summary>
    /// 根据实际出现的周次集合判断周模式：连续→Every，全奇→Odd，全偶→Even，否则→Custom。
    /// </summary>
    internal static (WeekPattern, string?) ClassifyWeekPattern(List<int> weeks, int startWeek, int endWeek)
    {
        if (weeks.Count == 0) return (WeekPattern.Every, null);

        var expected = Enumerable.Range(startWeek, endWeek - startWeek + 1).ToList();
        if (weeks.SequenceEqual(expected)) return (WeekPattern.Every, null);

        var oddExpected = expected.Where(w => w % 2 == 1).ToList();
        if (weeks.Count == oddExpected.Count && weeks.SequenceEqual(oddExpected))
            return (WeekPattern.Odd, null);

        var evenExpected = expected.Where(w => w % 2 == 0).ToList();
        if (weeks.Count == evenExpected.Count && weeks.SequenceEqual(evenExpected))
            return (WeekPattern.Even, null);

        return (WeekPattern.Custom, string.Join(',', weeks));
    }
}
