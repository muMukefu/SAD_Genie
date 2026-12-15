using System.Text.RegularExpressions;
using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;
using Ical.Net;
using Ical.Net.DataTypes;

namespace Genie.Api.Services.Ics;

public interface IIcsParser
{
    /// <summary>
    /// 解析 .ics 文本为课程草稿列表（不入库）。
    /// </summary>
    /// <param name="icsText">原始 .ics 文本</param>
    /// <param name="fallbackFirstMonday">.ics 不含教学周标尺事件时，使用的第 1 教学周周一</param>
    IcsParseResult Parse(string icsText, DateOnly? fallbackFirstMonday = null);
}

public class IcsParseResult
{
    public string AcademicYear { get; set; } = string.Empty;
    public string Semester { get; set; } = string.Empty;
    public DateOnly? FirstWeekMonday { get; set; }
    public List<IcsCourseDraft> Courses { get; set; } = new();
}

/// <summary>
/// 解析 tj-schedule 等工具生成的 RFC 5545 .ics：将离散展开的 VEVENT 聚合还原为
/// 课程（CourseOffering）+ 时间槽（CourseSchedule）结构。
/// </summary>
public class IcsParser : IIcsParser
{
    // 教学周标尺事件：SUMMARY "第 N 教学周"
    private static readonly Regex WeekMarker = new(@"^第\s*(\d+)\s*教学周$", RegexOptions.Compiled);
    // X-WR-CALNAME：同济课表 2026-2027学年度第1学期
    private static readonly Regex CalName = new(@"(\d{4}-\d{4})\s*学年度第\s*(\d+)\s*学期", RegexOptions.Compiled);
    // SUMMARY 里的 [i/N] 课次后缀与 " @ 教室" 后缀
    private static readonly Regex SessionCount = new(@"\s*\[\d+/\d+\]\s*$", RegexOptions.Compiled);

    public IcsParseResult Parse(string icsText, DateOnly? fallbackFirstMonday = null)
    {
        var result = new IcsParseResult();
        if (string.IsNullOrWhiteSpace(icsText)) return result;

        var calendars = CalendarCollection.Load(new StringReader(icsText));

        // 第一遍：提取校历（教学周标尺）与学年学期
        var weekMondays = new Dictionary<int, DateOnly>();
        foreach (var calendar in calendars)
        {
            // 从 X-WR-CALNAME 解析学年学期
            var calName = calendar.Properties
                .FirstOrDefault(p => string.Equals(p.Name, "X-WR-CALNAME", StringComparison.OrdinalIgnoreCase))
                ?.Value?.ToString();
            if (!string.IsNullOrEmpty(calName))
            {
                var m = CalName.Match(calName);
                if (m.Success)
                {
                    result.AcademicYear = m.Groups[1].Value;
                    result.Semester = m.Groups[2].Value;
                }
            }

            foreach (var evt in calendar.Events)
            {
                if (IsTransparent(evt.Transparency) && evt.Summary is not null)
                {
                    var wm = WeekMarker.Match(evt.Summary.Trim());
                    if (wm.Success && int.TryParse(wm.Groups[1].Value, out var week))
                    {
                        var monday = ToDateOnly(evt.Start);
                        if (monday.HasValue)
                            weekMondays[week] = monday.Value;
                    }
                }
            }
        }

        result.FirstWeekMonday = weekMondays.TryGetValue(1, out var firstMonday)
            ? firstMonday
            : fallbackFirstMonday;

        // 第二遍：解析真实课程事件
        var rawEvents = new List<ParsedEvent>();
        foreach (var calendar in calendars)
        {
            foreach (var evt in calendar.Events)
            {
                // 跳过教学周标尺（全天透明事件）
                if (IsTransparent(evt.Transparency)) continue;
                if (evt.Start is null) throw new global::Genie.Api.Common.DomainException("课表事件缺少时间");
                if (string.IsNullOrWhiteSpace(evt.Summary)) throw new global::Genie.Api.Common.DomainException("课表事件缺少标题");

                var start = ToDateTime(evt.Start);
                if (!start.HasValue) throw new global::Genie.Api.Common.DomainException("课表时间无法解析");

                var (name, location) = CleanSummary(evt.Summary, evt.Location);
                var (teacher, code) = ParseDescription(evt.Description);

                var end = ToDateTime(evt.End);

                int dayOfWeek = MapDayOfWeek(start.Value.DayOfWeek);
                int startPeriod = TongjiPeriodTable.ResolveStartPeriod(TimeOnly.FromDateTime(start.Value));
                int endPeriod = end.HasValue
                    ? TongjiPeriodTable.ResolveEndPeriod(TimeOnly.FromDateTime(end.Value))
                    : startPeriod;

                int? week = null;
                if (result.FirstWeekMonday.HasValue)
                {
                    var diffDays = (start.Value.Date - result.FirstWeekMonday.Value.ToDateTime(TimeOnly.MinValue)).TotalDays;
                    if (diffDays < 0) throw new global::Genie.Api.Common.DomainException("课次早于第一教学周，请检查校历");
                    if (diffDays >= 0)
                        week = (int)(diffDays / 7) + 1;
                }

                rawEvents.Add(new ParsedEvent(name, code, teacher, location, dayOfWeek, startPeriod, endPeriod, week));
            }
        }

        result.Courses = IcsCourseAggregator.Aggregate(rawEvents, result.AcademicYear, result.Semester);
        return result;
    }

    private static DateOnly? ToDateOnly(CalDateTime? dt)
    {
        var d = ToDateTime(dt);
        return d.HasValue ? DateOnly.FromDateTime(d.Value) : null;
    }

    /// <summary>
    /// CalDateTime → 本地 DateTime（Ical.Net 5.x 基于 NodaTime，直接取 Year/Month/... 分量；
    /// 时分已是 TZID 对应本地时间，如 Asia/Shanghai）。
    /// </summary>
    private static DateTime? ToDateTime(CalDateTime? dt)
    {
        if (dt is null) return null;
        return new DateTime(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, dt.Second, DateTimeKind.Local);
    }

    private static bool IsTransparent(string? transparency)
        => string.Equals(transparency, "TRANSPARENT", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// C# DayOfWeek（Sunday=0..Saturday=6）→ 模型约定（Monday=1..Sunday=7）。
    /// </summary>
    private static int MapDayOfWeek(DayOfWeek dow) => dow == DayOfWeek.Sunday ? 7 : (int)dow;

    /// <summary>
    /// 清洗 SUMMARY：去掉 [i/N] 课次后缀与 " @ 教室" 后缀；LOCATION 优先取 .ics 字段，
    /// 否则取 SUMMARY 里 @ 后面的教室名。
    /// </summary>
    private static (string Name, string? Location) CleanSummary(string summary, string? icsLocation)
    {
        var name = summary.Trim();
        name = SessionCount.Replace(name, string.Empty);

        string? titleRoom = null;
        var atIdx = name.LastIndexOf(" @ ", StringComparison.Ordinal);
        if (atIdx >= 0)
        {
            titleRoom = name[(atIdx + 3)..].Trim();
            name = name[..atIdx].Trim();
        }

        var location = !string.IsNullOrWhiteSpace(icsLocation) ? icsLocation.Trim() : titleRoom;
        return (name, location);
    }

    /// <summary>
    /// 解析 DESCRIPTION 中的教师与课程代码（tj-schedule 按 "教师: xxx" / "代码: xxx" 行输出）。
    /// </summary>
    private static (string? Teacher, string? Code) ParseDescription(string? desc)
    {
        if (string.IsNullOrWhiteSpace(desc)) return (null, null);

        var normalized = desc.Replace("\\n", "\n", StringComparison.Ordinal)
                            .Replace("\\N", "\n", StringComparison.Ordinal);
        string? teacher = null, code = null;
        foreach (var rawLine in normalized.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("教师:", StringComparison.Ordinal))
                teacher = line["教师:".Length..].Trim();
            else if (line.StartsWith("代码:", StringComparison.Ordinal))
            {
                var v = line["代码:".Length..].Trim();
                var paren = v.IndexOf('(');
                code = paren >= 0 ? v[..paren].Trim() : v;
            }
        }
        return (teacher, code);
    }

}
