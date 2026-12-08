using System.Text.RegularExpressions;
using Genie.Api.Services.Ics;

namespace Genie.Api.Services.Fetch;

/// <summary>
/// 复刻 tj-schedule cleaner.py 的纯函数清洗逻辑：
/// 校历基准日规整、节假日补全与过滤、教师名/教室清洗、离散时间展开。
/// 全部为静态纯函数，便于单元测试。
/// </summary>
internal static class TongjiCleaner
{
    private static readonly TimeSpan Cst = TimeSpan.FromHours(8);
    private static readonly Regex TeacherIdSuffix = new(@"[\(（]\d+[\)）]", RegexOptions.Compiled);
    private static readonly char[] TeacherSeparators = { ',', '，', '、', '/' };
    private static readonly Regex TermNamePattern =
        new(@"(\d{4}-\d{4})\s*学?年?度?第\s*([一二三四1-4])\s*学期", RegexOptions.Compiled);

    /// <summary>毫秒时间戳（CST）→ DateOnly。</summary>
    public static DateOnly MsToDate(long ms)
    {
        var dto = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToOffset(Cst);
        return new DateOnly(dto.Year, dto.Month, dto.Day);
    }

    /// <summary>校历 beginDay 规整到当周周一（ISO 周一=1）。</summary>
    public static DateOnly FirstMonday(long beginDayMs)
    {
        var begin = MsToDate(beginDayMs);
        var isoWeekday = ((int)begin.DayOfWeek + 6) % 7 + 1; // Mon=1..Sun=7
        return begin.AddDays(-(isoWeekday - 1));
    }

    /// <summary>从校历名称（如"2025-2026学年第一学期"）解析学年学期，失败返回空串。</summary>
    public static (string AcademicYear, string Semester) ParseTermName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return ("", "");
        var m = TermNamePattern.Match(name);
        if (!m.Success) return ("", "");
        var sm = m.Groups[2].Value switch
        {
            "一" or "1" => "1",
            "二" or "2" => "2",
            "三" or "3" => "3",
            "四" or "4" => "4",
            _ => "1",
        };
        return (m.Groups[1].Value, sm);
    }

    /// <summary>复刻 parse_holiday_ranges：补全黄金周/长假，返回放假公历日集合。</summary>
    public static HashSet<DateOnly> ParseHolidayRanges(List<TongjiRawHoliday> holidays, int calYear)
    {
        var set = new HashSet<DateOnly>();
        foreach (var h in holidays)
        {
            if (h.BeginDay is not long bMs || h.EndDay is not long eMs) continue;
            var start = MsToDate(bMs);
            var end = MsToDate(eMs);

            // 取 max(end, 目标补全日)：与 Python max(end_d, date(...)) 一致
            if (start.Month == 10 && start.Day == 1)
                end = end > new DateOnly(start.Year, 10, 7) ? end : new DateOnly(start.Year, 10, 7);
            else if (start.Month == 1 && start.Day == 1)
                end = end > new DateOnly(start.Year, 1, 3) ? end : new DateOnly(start.Year, 1, 3);
            else if (start.Month == 5 && start.Day == 1)
                end = end > new DateOnly(start.Year, 5, 5) ? end : new DateOnly(start.Year, 5, 5);
            else if (start == new DateOnly(2026, 9, 25))
                end = end > new DateOnly(2026, 9, 27) ? end : new DateOnly(2026, 9, 27);

            for (var d = start; d <= end; d = d.AddDays(1))
                set.Add(d);
        }

        // 兜底：calYear 国庆 10.1-10.7 + 次年元旦 1.1-1.3
        if (calYear > 0)
        {
            for (int day = 1; day <= 7; day++) set.Add(new DateOnly(calYear, 10, day));
            for (int day = 1; day <= 3; day++) set.Add(new DateOnly(calYear + 1, 1, day));
        }
        return set;
    }

    /// <summary>教师名去括号工号，多顿号/逗号/斜杠分割后用 ", " 连接。</summary>
    public static string CleanTeacherName(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var cleaned = TeacherIdSuffix.Replace(s, "");
        var parts = cleaned.Split(TeacherSeparators,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(", ", parts);
    }

    /// <summary>教室：优先 roomIdI18n，其次 roomLabel，否则"待定"。</summary>
    public static string CleanLocation(string? roomIdI18n, string? roomLabel)
    {
        var room = (roomIdI18n ?? "").Trim();
        if (room.Length > 0) return room;
        var label = (roomLabel ?? "").Trim();
        return label.Length > 0 ? label : "待定";
    }

    /// <summary>离散展开：把课表原始数据展开为 ParsedEvent 列表（已过滤节假日）。</summary>
    public static List<ParsedEvent> ExpandToEvents(
        List<TongjiRawCourse> courses, DateOnly firstMonday, HashSet<DateOnly> holidays)
    {
        var events = new List<ParsedEvent>();
        var validPeriods = TongjiPeriodTable.Periods.Select(p => p.No).ToHashSet();

        foreach (var course in courses)
        {
            var name = (course.CourseName ?? "").Trim();
            if (name.Length == 0) continue;
            var code = (course.CourseCode ?? "").Trim();
            var defaultTeacher = CleanTeacherName(course.TeacherName);

            foreach (var item in course.TimeTableList ?? new List<TongjiRawTimeTable>())
            {
                if (item.DayOfWeek is not int dow || item.TimeStart is not int startP) continue;
                var endP = item.TimeEnd ?? startP;
                if (!validPeriods.Contains(startP) || !validPeriods.Contains(endP)) continue;

                var teacher = CleanTeacherName(item.TeacherName);
                if (teacher.Length == 0) teacher = defaultTeacher;
                var location = CleanLocation(item.RoomIdI18n, item.RoomLable);

                foreach (var w in item.Weeks ?? new List<int>())
                {
                    var classDate = firstMonday.AddDays((w - 1) * 7 + (dow - 1));
                    if (holidays.Contains(classDate)) continue;
                    events.Add(new ParsedEvent(name, code, teacher, location, dow, startP, endP, w));
                }
            }
        }
        return events;
    }
}
