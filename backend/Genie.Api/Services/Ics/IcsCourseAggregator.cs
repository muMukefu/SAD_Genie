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
    /// 课程级按 (名称, 代码, 教师) 分组；时间槽级按 (周几, 起始节次, 结束节次, 教室) 分组，
    /// 同槽内所有事件的周次集合决定 StartWeek/EndWeek/WeekPattern。
    /// </summary>
    internal static List<IcsCourseDraft> Aggregate(List<ParsedEvent> events, string academicYear, string semester)
    {
        var ay = string.IsNullOrEmpty(academicYear) ? "未知" : academicYear;
        var sm = string.IsNullOrEmpty(semester) ? "1" : semester;

        return events
            .GroupBy(e => (e.Name, Code: e.Code ?? string.Empty, Teacher: e.Teacher ?? string.Empty))
            .Select(courseGroup =>
            {
                var first = courseGroup.First();
                var schedules = courseGroup
                    .GroupBy(e => (e.DayOfWeek, e.StartPeriod, e.EndPeriod, Location: e.Location ?? string.Empty))
                    .OrderBy(g => g.Key.DayOfWeek)
                    .ThenBy(g => g.Key.StartPeriod)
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
                            startWeek, endWeek, pattern, customWeeks, sg.Key.Location);
                    })
                    .ToList();

                return new IcsCourseDraft(
                    courseGroup.Key.Name,
                    string.IsNullOrEmpty(first.Code) ? null : first.Code,
                    string.IsNullOrEmpty(first.Teacher) ? null : first.Teacher,
                    ay, sm, schedules, Array.Empty<string>());
            })
            .OrderBy(c => c.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// 根据实际出现的周次集合判断周模式：连续→Every，全奇→Odd，全偶→Even，否则→Custom。
    /// </summary>
    private static (WeekPattern, string?) ClassifyWeekPattern(List<int> weeks, int startWeek, int endWeek)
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
