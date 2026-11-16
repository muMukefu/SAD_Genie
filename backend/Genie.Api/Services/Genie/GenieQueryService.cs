using System.Diagnostics;
using System.Text.RegularExpressions;
using Genie.Api.Data;
using Genie.Api.DTOs.Genie;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public interface IGenieQueryService
{
    Task<GenieQueryResponse> QueryAsync(Guid userId, string question, int tzOffsetMinutes, CancellationToken cancellationToken);
    Task<bool> RecordFeedbackAsync(Guid userId, Guid logId, bool liked, CancellationToken cancellationToken);
}

/// <summary>
/// Genie 通道一：结构化检索。
/// 意图识别（可插拔分类器）→ 查询 CampusEvent / CourseSchedule → 固定模板作答 →
/// 附来源与最后确认时间。事实一律来自数据库，不允许模型补全或猜测。
/// 每次查询同步写入 QueryLog（评测埋点）。
/// </summary>
public partial class GenieQueryService : IGenieQueryService
{
    private readonly GenieDbContext _db;
    private readonly IGenieIntentClassifier _classifier;

    public GenieQueryService(GenieDbContext db, IGenieIntentClassifier classifier)
    {
        _db = db;
        _classifier = classifier;
    }

    public async Task<GenieQueryResponse> QueryAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var intent = _classifier.Classify(question);
        var result = await HandleAsync(userId, question, intent, tzOffsetMinutes, cancellationToken);
        stopwatch.Stop();

        var responseTimeMs = (int)stopwatch.ElapsedMilliseconds;
        var wasSuccessful = result.AnswerType == GenieAnswerType.Structured;
        var log = new QueryLog
        {
            UserId = userId,
            Question = question,
            Intent = intent,
            AnswerType = result.AnswerType,
            WasSuccessful = wasSuccessful,
            ResponseTimeMs = responseTimeMs,
            References = result.Sources.Count > 0
                ? string.Join("、", result.Sources.Select(source => source.Label).Distinct())
                : null
        };
        _db.QueryLogs.Add(log);
        await _db.SaveChangesAsync(cancellationToken);

        return new GenieQueryResponse(log.Id, result.AnswerType, intent, result.Answer, result.EventId,
            result.Sources, result.Sources.Any(source => !source.Verified), responseTimeMs);
    }

    public async Task<bool> RecordFeedbackAsync(Guid userId, Guid logId, bool liked, CancellationToken cancellationToken)
    {
        var log = await _db.QueryLogs
            .SingleOrDefaultAsync(item => item.Id == logId && item.UserId == userId, cancellationToken);
        if (log is null)
            return false;

        log.UserFeedback = liked;
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<QueryResult> HandleAsync(Guid userId, string question, GenieIntent intent,
        int tzOffsetMinutes, CancellationToken cancellationToken)
    {
        var result = intent switch
        {
            GenieIntent.NextClass => await AnswerNextClassAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.UpcomingDDL => await AnswerUpcomingDdlAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.ExamQuery => await AnswerExamAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.LectureQuery => await AnswerLectureAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.LocationQuery => await AnswerLocationAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.ScheduleChangeQuery => await AnswerScheduleChangeAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.ConceptQuery => QueryResult.Of(
                GenieAnswerType.Concept,
                "这个问题属于概念性问题。当前版本 Genie 已开放课程安排、考试、DDL、讲座和教室地点等事实查询；概念问答通道即将上线，建议先在对应课程板块提问，同学或助教会回复你。"),
            _ => QueryResult.Of(
                GenieAnswerType.Refused,
                "抱歉，我暂时只擅长回答课程安排、考试、DDL、讲座和教室地点等问题。你可以试试：\n· 我下节课是什么？\n· 数据库考试什么时候？\n· 这周有什么DDL？\n· 最近有哪些讲座？\n· 明天有没有调课？")
        };

        // 混合问题：事实部分已回答，概念部分引导到后续通道，避免把 AI 建议误当成官方安排。
        if (result.AnswerType == GenieAnswerType.Structured
            && ContainsAny(question, "复习", "重点", "怎么准备", "如何准备", "review", "prepare"))
        {
            result.Answer += "\n\n复习建议属于概念问答，将在后续版本由 Genie 基于课程资料生成；当前建议先在课程板块提问。";
        }

        if (result.AnswerType == GenieAnswerType.Structured && result.Sources.Any(source => !source.Verified))
        {
            result.Answer += "\n\n⚠ 其中部分信息尚未经确认，请以教务通知为准。";
        }

        return result;
    }

    // ---------------------------------------------------------------- 意图处理

    private async Task<QueryResult> AnswerExamAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var range = ParseTimeRange(question, tzOffsetMinutes);
        var courses = await MatchCoursesAsync(userId, question, cancellationToken);

        var query = VisibleEvents(userId).AsNoTracking().Include(item => item.CourseOffering)
            .Where(item => item.EventType == CampusEventType.Exam && item.Status == CampusEventStatus.Published);
        if (courses.Count == 1)
        {
            query = query.Where(item => item.CourseOfferingId == courses[0].Id);
        }
        else if (courses.Count > 1)
        {
            var courseIds = courses.Select(course => course.Id).ToList();
            query = query.Where(item => item.CourseOfferingId != null && courseIds.Contains(item.CourseOfferingId.Value));
        }

        var exams = (await query.ToListAsync(cancellationToken))
            .Where(item => (item.DueTime ?? item.StartTime) is DateTimeOffset anchor
                && (range.From is null || anchor >= range.From)
                && (range.To is null || anchor < range.To))
            .OrderBy(item => item.DueTime ?? item.StartTime)
            .ToList();

        if (exams.Count == 0)
        {
            var coursePart = courses.Count switch
            {
                0 => "你加入的课程",
                1 => $"《{courses[0].Name}》",
                _ => string.Join("、", courses.Select(course => $"《{course.Name}》"))
            };
            return QueryResult.Of(GenieAnswerType.Structured, $"{coursePart}暂无考试安排信息。", null, Array.Empty<GenieAnswerSource>());
        }

        var upcoming = exams.Where(item => (item.DueTime ?? item.StartTime) >= DateTimeOffset.UtcNow).ToList();
        var displayed = upcoming.Count > 0 ? upcoming : exams;
        var lines = displayed.Take(5).Select(item =>
        {
            var anchor = item.DueTime ?? item.StartTime;
            var courseName = item.CourseOffering?.Name ?? "（课程未关联）";
            var location = string.IsNullOrWhiteSpace(item.Location) ? "地点尚未确定" : item.Location;
            var suffix = anchor < DateTimeOffset.UtcNow ? "（已结束）" : string.Empty;
            return $"· 《{courseName}》{item.Title}：{FormatTime(anchor!.Value, tzOffsetMinutes)}，{location}{suffix}";
        }).ToList();

        var answer = upcoming.Count == 0 ? "以下考试已结束：\n" : string.Empty;
        answer += string.Join("\n", lines);
        if (displayed.Count > 5)
            answer += $"\n（共 {displayed.Count} 场，仅列出时间最近的 5 场）";

        return QueryResult.Of(GenieAnswerType.Structured, answer,
            displayed.Count == 1 ? displayed[0].Id : null, BuildSources(displayed.Take(5)));
    }

    private async Task<QueryResult> AnswerUpcomingDdlAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var range = ParseTimeRange(question, tzOffsetMinutes);
        var now = DateTimeOffset.UtcNow;
        var from = range.From ?? now;
        var to = range.To ?? now.AddDays(7);

        var items = await VisibleEvents(userId).AsNoTracking().Include(item => item.CourseOffering)
            .Where(item => item.Status == CampusEventStatus.Published
                && item.DueTime != null
                && (item.EventType == CampusEventType.Assignment || item.EventType == CampusEventType.PersonalTask))
            .ToListAsync(cancellationToken);

        var due = items
            .Where(item => item.DueTime >= from && item.DueTime < to)
            .OrderBy(item => item.DueTime)
            .ToList();

        if (due.Count == 0)
            return QueryResult.Of(GenieAnswerType.Structured, "未来 7 天没有截止的作业或任务。", null, Array.Empty<GenieAnswerSource>());

        var lines = due.Take(5).Select(item =>
        {
            var courseName = item.EventType == CampusEventType.PersonalTask
                ? "个人任务"
                : item.CourseOffering?.Name ?? "（课程未关联）";
            return $"· 《{courseName}》{item.Title} 截止：{FormatTime(item.DueTime!.Value, tzOffsetMinutes)}";
        }).ToList();

        var answer = $"未来 7 天有 {due.Count} 项作业/任务待截止：\n" + string.Join("\n", lines);
        if (due.Count > 5)
            answer += $"\n（共 {due.Count} 项，仅列出最近的 5 项）";

        return QueryResult.Of(GenieAnswerType.Structured, answer,
            due.Count == 1 ? due[0].Id : null, BuildSources(due.Take(5)));
    }

    private async Task<QueryResult> AnswerLectureAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var range = ParseTimeRange(question, tzOffsetMinutes);
        var now = DateTimeOffset.UtcNow;

        var lectures = (await VisibleEvents(userId).AsNoTracking()
            .Where(item => item.EventType == CampusEventType.Lecture && item.Status == CampusEventStatus.Published)
            .ToListAsync(cancellationToken))
            .Where(item => (item.DueTime ?? item.StartTime) is DateTimeOffset anchor
                && anchor >= now
                && (range.To is null || anchor < range.To))
            .OrderBy(item => item.DueTime ?? item.StartTime)
            .ToList();

        if (lectures.Count == 0)
        {
            return QueryResult.Of(GenieAnswerType.Structured,
                "近期暂无讲座安排。可以在讲座列表按学院/主题筛选并订阅感兴趣的讲座。", null, Array.Empty<GenieAnswerSource>());
        }

        var lines = lectures.Take(5).Select(item =>
        {
            var anchor = item.DueTime ?? item.StartTime;
            var location = string.IsNullOrWhiteSpace(item.Location) ? "地点待定" : item.Location;
            var line = $"· {item.Title}：{FormatTime(anchor!.Value, tzOffsetMinutes)}，{location}";
            if (!string.IsNullOrWhiteSpace(item.Description))
                line += $"\n  {Truncate(item.Description, 60)}";
            return line;
        }).ToList();

        var answer = $"近期共有 {lectures.Count} 场讲座：\n" + string.Join("\n", lines);
        if (lectures.Count > 5)
            answer += $"\n（共 {lectures.Count} 场，仅列出最近的 5 场）";
        answer += "\n\n订阅讲座后，Genie 会在开始前 1 天和 1 小时提醒你。";

        return QueryResult.Of(GenieAnswerType.Structured, answer,
            lectures.Count == 1 ? lectures[0].Id : null, BuildSources(lectures.Take(5)));
    }

    private async Task<QueryResult> AnswerLocationAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var courses = await MatchCoursesAsync(userId, question, cancellationToken);
        if (courses.Count == 0)
        {
            return QueryResult.Of(GenieAnswerType.Structured,
                "请告诉我想查哪门课的地点，例如：\"数据库考试在哪里？\"或\"系统分析的教室在哪？\"", null, Array.Empty<GenieAnswerSource>());
        }

        var courseIds = courses.Select(course => course.Id).ToList();
        var now = DateTimeOffset.UtcNow;

        var events = (await VisibleEvents(userId).AsNoTracking().Include(item => item.CourseOffering)
            .Where(item => item.Status == CampusEventStatus.Published
                && item.EventType != CampusEventType.PersonalTask
                && item.CourseOfferingId != null && courseIds.Contains(item.CourseOfferingId.Value))
            .ToListAsync(cancellationToken))
            .Where(item => (item.DueTime ?? item.StartTime) is DateTimeOffset anchor && anchor >= now)
            .OrderBy(item => item.DueTime ?? item.StartTime)
            .ToList();

        var eventLines = events
            .Where(item => !string.IsNullOrWhiteSpace(item.Location))
            .Take(3)
            .Select(item =>
            {
                var anchor = item.DueTime ?? item.StartTime;
                return $"· 《{item.CourseOffering?.Name}》{item.Title}：{FormatTime(anchor!.Value, tzOffsetMinutes)}，{item.Location}";
            })
            .ToList();

        var scheduleLines = await _db.CourseSchedules.AsNoTracking()
            .Where(schedule => courseIds.Contains(schedule.CourseOfferingId))
            .OrderBy(schedule => schedule.DayOfWeek).ThenBy(schedule => schedule.StartPeriod)
            .Take(3)
            .Select(schedule => new
            {
                schedule.CourseOffering.Name,
                schedule.DayOfWeek,
                schedule.StartPeriod,
                schedule.EndPeriod,
                schedule.Classroom
            })
            .ToListAsync(cancellationToken);

        var lines = eventLines
            .Concat(scheduleLines.Select(schedule =>
                $"· 《{schedule.Name}》课表：{FormatWeekday(schedule.DayOfWeek)}第{schedule.StartPeriod}-{schedule.EndPeriod}节，{schedule.Classroom ?? "教室待定"}"))
            .ToList();

        if (lines.Count == 0)
        {
            return QueryResult.Of(GenieAnswerType.Structured,
                $"《{string.Join("》、《", courses.Select(course => course.Name))}》暂无地点信息。", null, Array.Empty<GenieAnswerSource>());
        }

        var answer = string.Join("\n", lines);
        if (events.Any(item => string.IsNullOrWhiteSpace(item.Location)))
            answer += "\n（部分活动地点尚未确定，确定后会随提醒同步）";

        return QueryResult.Of(GenieAnswerType.Structured, answer,
            events.Count == 1 && !string.IsNullOrWhiteSpace(events[0].Location) ? events[0].Id : null,
            BuildSources(events.Take(3)));
    }

    private async Task<QueryResult> AnswerScheduleChangeAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var changes = (await VisibleEvents(userId).AsNoTracking().Include(item => item.CourseOffering)
            .Where(item => item.EventType == CampusEventType.ClassChange && item.Status == CampusEventStatus.Published)
            .ToListAsync(cancellationToken))
            .Where(item => (item.DueTime ?? item.StartTime) is DateTimeOffset anchor && anchor >= now.AddDays(-1))
            .OrderBy(item => item.DueTime ?? item.StartTime)
            .ToList();

        if (changes.Count == 0)
        {
            return QueryResult.Of(GenieAnswerType.Structured, "暂无调课、停课或教室变更信息。", null, Array.Empty<GenieAnswerSource>());
        }

        var lines = changes.Take(5).Select(item =>
        {
            var anchor = item.DueTime ?? item.StartTime;
            var location = string.IsNullOrWhiteSpace(item.Location) ? "地点待定" : item.Location;
            return $"· 《{item.CourseOffering?.Name ?? "（课程未关联）"}》{item.Title}：{FormatTime(anchor!.Value, tzOffsetMinutes)}，{location}";
        }).ToList();

        var answer = $"共 {changes.Count} 条课程变更：\n" + string.Join("\n", lines);
        if (changes.Count > 5)
            answer += $"\n（共 {changes.Count} 条，仅列出最近的 5 条）";

        return QueryResult.Of(GenieAnswerType.Structured, answer,
            changes.Count == 1 ? changes[0].Id : null, BuildSources(changes.Take(5)));
    }

    private async Task<QueryResult> AnswerNextClassAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
        var now = DateTimeOffset.UtcNow.ToOffset(offset);
        var range = ParseTimeRange(question, tzOffsetMinutes);

        // 周X → 直接使用该星期；今天/明天/后天 → 用范围首日推导；否则默认今天。
        int targetDay;
        string dayLabel;
        if (range.Weekday is int weekday)
        {
            targetDay = weekday;
            var weekdayDate = range.From is DateTimeOffset weekdayFrom ? weekdayFrom.ToOffset(offset).Date : now.Date;
            dayLabel = weekdayDate == now.Date ? "今天" : FormatWeekday(weekday);
        }
        else if (range.From is DateTimeOffset from)
        {
            var fromDate = from.ToOffset(offset).Date;
            targetDay = ((int)fromDate.DayOfWeek + 6) % 7 + 1;
            dayLabel = fromDate == now.Date ? "今天"
                : fromDate == now.Date.AddDays(1) ? "明天"
                : fromDate == now.Date.AddDays(2) ? "后天"
                : FormatWeekday(targetDay);
        }
        else
        {
            targetDay = ((int)now.DayOfWeek + 6) % 7 + 1;
            dayLabel = "今天";
        }

        var schedules = await _db.CourseSchedules.AsNoTracking()
            .Where(schedule => schedule.DayOfWeek == targetDay
                && _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                    && enrollment.CourseOfferingId == schedule.CourseOfferingId
                    && enrollment.Status == EnrollmentStatus.Active))
            .OrderBy(schedule => schedule.StartPeriod)
            .Select(schedule => new
            {
                schedule.CourseOffering.Name,
                schedule.StartPeriod,
                schedule.EndPeriod,
                schedule.Classroom
            })
            .ToListAsync(cancellationToken);

        if (schedules.Count == 0)
            return QueryResult.Of(GenieAnswerType.Structured, $"{dayLabel}没有课。", null, Array.Empty<GenieAnswerSource>());

        var lines = schedules.Take(6).Select(schedule =>
            $"· 第{schedule.StartPeriod}-{schedule.EndPeriod}节《{schedule.Name}》（{schedule.Classroom ?? "教室待定"}）").ToList();
        var answer = $"{dayLabel}共有 {schedules.Count} 节课：\n" + string.Join("\n", lines);
        if (schedules.Count > 6)
            answer += $"\n（共 {schedules.Count} 节）";
        answer += "\n\n节次对应的具体时间以学校节次表为准。";

        return QueryResult.Of(GenieAnswerType.Structured, answer, null,
            new[] { new GenieAnswerSource("课程表", null, null, true) });
    }

    // ---------------------------------------------------------------- 工具方法

    /// <summary>
    /// 用户可见事件（与 CampusEventService.VisibleQuery 同语义）：
    /// 校园公开 / 本人所有 / 已加入课程的课程事件。
    /// </summary>
    private IQueryable<CampusEvent> VisibleEvents(Guid userId)
    {
        return _db.CampusEvents.Where(item =>
            item.Scope == EventScope.Campus
            || item.OwnerUserId == userId
            || (item.CourseOfferingId != null
                && _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                    && enrollment.CourseOfferingId == item.CourseOfferingId
                    && enrollment.Status == EnrollmentStatus.Active)));
    }

    /// <summary>
    /// 从问题中匹配用户已加入的课程：完整名称、课程代码，或课程名前缀
    /// （如"数据库考试"命中《数据库系统》，"系统分析"命中《系统分析与设计》）。
    /// 可能命中多门课程时全部返回，由各处理器分别列出。
    /// </summary>
    private async Task<IReadOnlyList<(Guid Id, string Name)>> MatchCoursesAsync(Guid userId, string question,
        CancellationToken cancellationToken)
    {
        var enrolled = await _db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.UserId == userId && enrollment.Status == EnrollmentStatus.Active)
            .Select(enrollment => new { enrollment.CourseOffering.Id, enrollment.CourseOffering.Name, enrollment.CourseOffering.Code })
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

    private static IReadOnlyList<GenieAnswerSource> BuildSources(IEnumerable<CampusEvent> events)
    {
        return events
            .DistinctBy(item => item.Id)
            .Select(item => new GenieAnswerSource(
                SourceLabel(item.SourceType),
                item.SourceUrl,
                item.LastVerifiedAt,
                item.LastVerifiedAt is not null))
            .ToList();
    }

    private static string SourceLabel(EventSourceType sourceType) => sourceType switch
    {
        EventSourceType.SchoolSystem => "学校系统导入",
        EventSourceType.CourseStaff => "教师/课程管理员发布",
        EventSourceType.Community => "同学共享",
        EventSourceType.Imported => "自动导入",
        _ => "用户录入"
    };

    private static string FormatTime(DateTimeOffset time, int tzOffsetMinutes)
        => time.ToOffset(TimeSpan.FromMinutes(tzOffsetMinutes)).ToString("M月d日 HH:mm");

    private static string FormatWeekday(int dayOfWeek) => dayOfWeek switch
    {
        1 => "周一", 2 => "周二", 3 => "周三", 4 => "周四", 5 => "周五", 6 => "周六", _ => "周日"
    };

    private static string Truncate(string text, int maxLength)
        => text.Length <= maxLength ? text : text[..maxLength] + "…";

    private static bool ContainsAny(string text, params string[] keywords)
        => keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// 解析问题中的时间表达：今天/明天/后天/本周/下周/周X（含"下周三"）。
    /// </summary>
    private static TimeRange ParseTimeRange(string question, int tzOffsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
        var now = DateTimeOffset.UtcNow.ToOffset(offset);
        var today = now.Date;

        // 下周三 / 下星期X / 下礼拜X
        var nextWeekMatch = NextWeekWeekdayRegex().Match(question);
        if (nextWeekMatch.Success)
        {
            var day = WeekdayNumber(nextWeekMatch.Groups[1].Value);
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            var target = monday.AddDays(7 + day - 1);
            return new TimeRange(target, target.AddDays(1), day);
        }

        // 周三 / 本周三 / 星期X
        var weekMatch = WeekdayRegex().Match(question);
        if (weekMatch.Success)
        {
            var day = WeekdayNumber(weekMatch.Groups[1].Value);
            var current = ((int)today.DayOfWeek + 6) % 7 + 1;
            var delta = (day - current + 7) % 7;
            var target = today.AddDays(delta);
            return new TimeRange(target, target.AddDays(1), day);
        }

        if (question.Contains("今天"))
            return new TimeRange(today, today.AddDays(1), null);
        if (question.Contains("明天") || question.Contains("明日"))
            return new TimeRange(today.AddDays(1), today.AddDays(2), null);
        if (question.Contains("后天"))
            return new TimeRange(today.AddDays(2), today.AddDays(3), null);

        var mondayOfThisWeek = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        if (question.Contains("下周"))
            return new TimeRange(mondayOfThisWeek.AddDays(7), mondayOfThisWeek.AddDays(14), null);
        if (question.Contains("本周") || question.Contains("这周"))
            return new TimeRange(mondayOfThisWeek, mondayOfThisWeek.AddDays(7), null);

        return new TimeRange(null, null, null);
    }

    private static int WeekdayNumber(string chinese) => chinese switch
    {
        "一" => 1, "二" => 2, "三" => 3, "四" => 4, "五" => 5, "六" => 6, _ => 7
    };

    [GeneratedRegex("下(?:周|星期|礼拜)([一二三四五六日天])")]
    private static partial Regex NextWeekWeekdayRegex();

    [GeneratedRegex("(?:本周|这周|周|星期|礼拜)([一二三四五六日天])")]
    private static partial Regex WeekdayRegex();

    private readonly record struct TimeRange(DateTimeOffset? From, DateTimeOffset? To, int? Weekday);

    private sealed class QueryResult
    {
        public GenieAnswerType AnswerType { get; }
        public string Answer { get; set; }
        public Guid? EventId { get; }
        public IReadOnlyList<GenieAnswerSource> Sources { get; }

        public QueryResult(GenieAnswerType answerType, string answer, Guid? eventId,
            IReadOnlyList<GenieAnswerSource> sources)
        {
            AnswerType = answerType;
            Answer = answer;
            EventId = eventId;
            Sources = sources;
        }

        public static QueryResult Of(GenieAnswerType answerType, string answer,
            Guid? eventId = null, IReadOnlyList<GenieAnswerSource>? sources = null)
            => new(answerType, answer, eventId, sources ?? Array.Empty<GenieAnswerSource>());
    }
}
