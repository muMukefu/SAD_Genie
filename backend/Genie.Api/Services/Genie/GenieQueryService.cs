using System.Diagnostics;
using System.Text.RegularExpressions;
using Genie.Api.Data;
using Genie.Api.DTOs.Genie;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Ics;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public interface IGenieQueryService
{
    Task<GenieQueryResponse> QueryAsync(Guid userId, string question, int tzOffsetMinutes, CancellationToken cancellationToken);
    Task<bool> RecordFeedbackAsync(Guid userId, Guid logId, bool liked, CancellationToken cancellationToken);
}

/// <summary>
/// Genie 通道一：结构化检索。
/// 意图识别（可插拔分类器）→ 查询 Todo / CourseSchedule → 固定模板作答 →
/// 附来源与最后确认时间。事实一律来自数据库，不允许模型补全或猜测。
/// 每次查询同步写入 QueryLog（评测埋点）。
/// </summary>
public partial class GenieQueryService : IGenieQueryService
{
    private readonly GenieDbContext _db;
    private readonly IGenieIntentClassifier _classifier;
    private readonly ICourseMatcher _courseMatcher;
    private readonly IConceptQaService _conceptQaService;
    private readonly GenieChatModelClient? _model;

    public GenieQueryService(GenieDbContext db, IGenieIntentClassifier classifier,
        ICourseMatcher courseMatcher, IConceptQaService conceptQaService, GenieChatModelClient? model = null)
    {
        _db = db;
        _classifier = classifier;
        _courseMatcher = courseMatcher;
        _conceptQaService = conceptQaService;
        _model = model;
    }

    public async Task<GenieQueryResponse> QueryAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var normalized = NormalizeSpokenDate(question);
        var local = _classifier.Classify(normalized);
        var intent = local;
        var result = await HandleAsync(userId, normalized, intent, tzOffsetMinutes, cancellationToken);
        var usedPlan = false;
        var planAttempted = false;
        if (_model != null && (local == GenieIntent.Unknown || result.NeedsParsing && !NamedCourseQuestion().IsMatch(normalized))
            && !ContainsAny(normalized, "退课", "选课", "退选", "加课", "换课", "免修"))
        {
            var plan = await _model.ParseAsync(userId, normalized, cancellationToken);
            planAttempted = plan != null;
            if (plan != null && (local == GenieIntent.Unknown || local == plan.Intent)
                && await ValidatePlanAsync(userId, normalized, plan, cancellationToken) is string parsed)
            {
                intent = plan.Intent;
                if (parsed != normalized || intent != local)
                {
                    result = await HandleAsync(userId, parsed, intent, tzOffsetMinutes, cancellationToken);
                    usedPlan = true;
                }
            }
        }
        // 模型也没有把它当成校园查询时，用同一模型给出通用回答；选退课等非 Genie 职责的问题保持明确拒答。
        if (!usedPlan && !planAttempted && intent == GenieIntent.Unknown
            && result.AnswerType == GenieAnswerType.Refused && _model != null
            && !ContainsAny(normalized, "退课", "选课", "退选", "加课", "换课", "免修"))
        {
            if (await _model.AnswerGeneralAsync(userId, normalized, cancellationToken) is string general)
                result = QueryResult.General(general);
        }
        stopwatch.Stop();

        var responseTimeMs = (int)stopwatch.ElapsedMilliseconds;
        var wasSuccessful = result.AnswerType == GenieAnswerType.Structured || result.WasAnswered;
        var log = new QueryLog
        {
            UserId = userId,
            Question = question,
            Intent = intent,
            AnswerType = result.AnswerType,
            WasSuccessful = wasSuccessful,
            Confidence = result.Confidence,
            UsedModel = result.UsedModel || usedPlan,
            ResponseTimeMs = responseTimeMs,
            References = result.Sources.Count > 0
                ? string.Join("、", result.Sources.Select(source => source.Label).Distinct())
                : null
        };
        _db.QueryLogs.Add(log);
        await _db.SaveChangesAsync(cancellationToken);

        return new GenieQueryResponse(log.Id, result.AnswerType, intent, result.Answer, result.EventId,
            result.Sources, result.Sources.Any(source => !source.Verified), result.Confidence, responseTimeMs);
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
            GenieIntent.NextClass => await AnswerTimetableAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.UpcomingDDL => await AnswerUpcomingDdlAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.ExamQuery => await AnswerExamAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.LectureQuery => await AnswerLectureAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.LocationQuery when HasScheduleTime(question) =>
                await AnswerTimetableAsync(userId, question, tzOffsetMinutes, cancellationToken, location: true),
            GenieIntent.LocationQuery => await AnswerLocationAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.ScheduleChangeQuery => await AnswerScheduleChangeAsync(userId, question, tzOffsetMinutes, cancellationToken),
            GenieIntent.ConceptQuery => await AnswerConceptAsync(userId, question, cancellationToken),
            GenieIntent.MyPostCountQuery => await AnswerPostCountAsync(userId, cancellationToken),
            _ => QueryResult.Of(
                GenieAnswerType.Refused,
                "我没太确定你想问什么，可以换个说法再问我一次。例如：\n· 我下节课是什么？\n· 明天有什么课？\n· 数据库考试什么时候？\n· 这周有什么DDL？\n· 最近有哪些讲座？\n· 明天有没有调课？")
        };

        // 混合问题：事实部分已回答，概念部分引导到后续通道，避免把 AI 建议误当成官方安排。
        if (result.AnswerType == GenieAnswerType.Structured
            && ContainsAny(question, "复习", "重点", "怎么准备", "如何准备", "review", "prepare"))
        {
            result.Answer += "\n\n复习建议属于概念问答，将在后续版本由 Genie 基于课程资料生成；当前建议先在学习交流区提问。";
        }

        if (result.AnswerType == GenieAnswerType.Structured && result.Sources.Any(source => !source.Verified))
        {
            result.Answer += "\n\n⚠ 其中部分信息尚未经确认，请以教务通知为准。";
        }

        return result;
    }

    // ---------------------------------------------------------------- 意图处理

    private async Task<QueryResult> AnswerConceptAsync(Guid userId, string question,
        CancellationToken cancellationToken)
    {
        var result = await _conceptQaService.AnswerAsync(userId, question, cancellationToken);
        return QueryResult.Concept(result.Answer, result.Sources, result.WasAnswered,
            result.Confidence, result.UsedModel);
    }

    private async Task<QueryResult> AnswerPostCountAsync(Guid userId, CancellationToken cancellationToken)
    {
        var count = await _db.Posts.AsNoTracking().CountAsync(post => post.AuthorId == userId, cancellationToken);
        var answer = count == 0
            ? "你还没有在学习交流区发布过帖子。可以发布学习心得或提出问题。"
            : $"你目前在学习交流区共发布了 {count} 篇帖子。";
        return QueryResult.Of(GenieAnswerType.Structured, answer, null,
            new[] { new GenieAnswerSource("学习交流区", null, null, true) });
    }

    private async Task<QueryResult> AnswerExamAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var mentions = await _courseMatcher.FindMentionsAsync(userId, question, cancellationToken);
        var range = ParseTimeRange(WithoutCourseMentions(question, mentions), tzOffsetMinutes);
        if (range.Invalid)
            return QueryResult.Of(GenieAnswerType.Structured, "请检查日期或日期范围。");
        var courses = MentionedCourses(mentions);
        if (courses.Count == 0)
        {
            var enrolled = await _courseMatcher.GetEnrolledAsync(userId, cancellationToken);
            return QueryResult.Of(GenieAnswerType.Structured, CourseClarification(enrolled, "考试"));
        }
        var ambiguous = AmbiguousCourses(mentions);
        if (ambiguous.Count > 0)
            return QueryResult.Of(GenieAnswerType.Structured, CourseConflictClarification(ambiguous, "考试"));

        var courseIds = courses.Select(course => course.Id).ToList();
        var query = CourseEvents(userId, courseIds)
            .Where(item => item.Type == TodoType.Exam && item.Status == TodoStatus.Published);

        var exams = (await query.ToListAsync(cancellationToken))
            .Where(item => (item.DueTime ?? item.StartTime) is DateTimeOffset anchor
                && (range.From is null || anchor >= range.From)
                && (range.To is null || anchor < range.To))
            .OrderBy(item => item.DueTime ?? item.StartTime)
            .ToList();

        if (exams.Count == 0)
        {
            var coursePart = FormatCourses(courses);
            return QueryResult.Of(GenieAnswerType.Structured, $"{coursePart}暂无考试安排信息。", null, Array.Empty<GenieAnswerSource>());
        }

        var upcoming = exams.Where(item => (item.DueTime ?? item.StartTime) >= DateTimeOffset.UtcNow).ToList();
        var displayed = courses.Count == 1 && upcoming.Count > 0 ? upcoming : exams;
        var lines = displayed.Take(5).Select(item =>
        {
            var anchor = item.DueTime ?? item.StartTime;
            var courseName = CourseNameOf(item);
            var location = string.IsNullOrWhiteSpace(item.Location) ? "地点尚未确定" : item.Location;
            var suffix = anchor < DateTimeOffset.UtcNow ? "（已结束）" : string.Empty;
            return $"· 《{courseName}》{item.Title}：{FormatTime(anchor!.Value, tzOffsetMinutes)}，{location}{suffix}";
        }).ToList();

        var answer = upcoming.Count == 0 ? "以下考试已结束：\n" : string.Empty;
        answer += string.Join("\n", lines);
        var missing = courses.Where(course => exams.All(exam => CourseIdOf(exam) != course.Id)).ToList();
        if (missing.Count > 0)
            answer += $"\n{FormatCourses(missing)}暂无所查时段的考试安排。";
        if (displayed.Count > 5)
            answer += $"\n（共 {displayed.Count} 场，仅列出时间最近的 5 场）";

        return QueryResult.Of(GenieAnswerType.Structured, answer,
            displayed.Count == 1 ? displayed[0].Id : null, BuildSources(displayed.Take(5)));
    }

    private async Task<QueryResult> AnswerUpcomingDdlAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var mentions = await _courseMatcher.FindMentionsAsync(userId, question, cancellationToken);
        var courses = MentionedCourses(mentions);
        var ambiguous = AmbiguousCourses(mentions);
        if (ambiguous.Count > 0)
            return QueryResult.Of(GenieAnswerType.Structured, CourseConflictClarification(ambiguous, "作业"));

        var timeQuestion = WithoutCourseMentions(question, mentions);
        var ranges = ParseDateRanges(timeQuestion, tzOffsetMinutes);
        if (ranges.Any(range => range.Invalid))
            return QueryResult.Of(GenieAnswerType.Structured, "请检查日期或日期范围。");
        var weekMatch = TeachingWeekExpression().Match(timeQuestion);
        if (weekMatch.Success)
        {
            var week = ParseTeachingWeek(weekMatch.Groups["number"].Value);
            if (week is < 1 or > 30)
                return QueryResult.Of(GenieAnswerType.Structured, "请输入第 1 至第 30 教学周。");
            var courseScope = courses.Select(course => course.Id).ToHashSet();
            var dates = (await EnrolledCalendarsAsync(userId, cancellationToken))
                .Where(entry => courseScope.Count == 0 || courseScope.Contains(entry.CourseId))
                .Select(entry => entry.FirstWeekMonday).Distinct().Take(2).ToList();
            if (dates.Count != 1 || dates[0] is not DateOnly firstMonday || firstMonday > DateOnly.MaxValue.AddDays(-210))
                return QueryResult.Of(GenieAnswerType.Structured, "无法确认该查询的学期起始日期，请提供公历日期或指定有校历的课程。");
            var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
            var monday = firstMonday.AddDays((week - 1) * 7);
            var start = new DateTimeOffset(monday.ToDateTime(TimeOnly.MinValue), offset);
            ranges = TeachingWeekIntervals(timeQuestion)
                .Select(span => new TimeRange(start.AddDays(span.First - 1), start.AddDays(span.Last)))
                .ToList();
        }
        if (MentionsUnmatchedCourse(timeQuestion))
        {
            var enrolled = await _courseMatcher.GetEnrolledAsync(userId, cancellationToken);
            return QueryResult.Unresolved(CourseClarification(enrolled, "作业"));
        }

        var periodLabel = ranges.Count == 0 ? "未来 7 天" : string.Join("、", ranges
            .Select(range => FormatDateRange(range.From!.Value, range.To!.Value, tzOffsetMinutes)).Distinct());
        if (ranges.Count == 0)
            ranges = new[] { new TimeRange(now, now.AddDays(7)) };
        var courseIds = courses.Select(course => course.Id).ToList();
        var scopes = weekMatch.Success ? new List<DdlScope>() : DdlScopes(timeQuestion, mentions, ranges);
        if (scopes.Count == 0)
            scopes.Add(new DdlScope(courseIds, ranges));
        var query = CourseEvents(userId, courseIds)
            .Where(item => item.Status == TodoStatus.Published
                && item.DueTime != null
                && item.Type == TodoType.Assignment);
        var items = await query.ToListAsync(cancellationToken);

        var due = items
            .Where(item => scopes.Any(scope =>
                (scope.CourseIds.Count == 0 || CourseIdOf(item) is Guid id && scope.CourseIds.Contains(id))
                && scope.Ranges.Any(range => item.DueTime >= range.From && item.DueTime < range.To)))
            .OrderBy(item => item.DueTime)
            .ToList();

        if (due.Count == 0)
        {
            var scope = FormatCourses(courses);
            return QueryResult.Of(GenieAnswerType.Structured, $"{scope}{periodLabel}没有截止的作业或任务。",
                null, Array.Empty<GenieAnswerSource>());
        }

        var lines = due.Take(5).Select(item =>
        {
            var courseName = CourseNameOf(item);
            return $"· 《{courseName}》{item.Title} 截止：{FormatTime(item.DueTime!.Value, tzOffsetMinutes)}";
        }).ToList();

        var answer = $"{periodLabel}有 {due.Count} 项作业/任务截止：\n" + string.Join("\n", lines);
        var missing = courses.Where(course => due.All(item => CourseIdOf(item) != course.Id)).ToList();
        if (missing.Count > 0)
            answer += $"\n{FormatCourses(missing)}在该时段没有截止的作业或任务。";
        if (due.Count > 5)
            answer += $"\n（共 {due.Count} 项，仅列出最近的 5 项）";

        return QueryResult.Of(GenieAnswerType.Structured, answer,
            due.Count == 1 ? due[0].Id : null, BuildSources(due.Take(5)));
    }

    private async Task<QueryResult> AnswerLectureAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var range = ParseTimeRange(question, tzOffsetMinutes);
        if (range.Invalid)
            return QueryResult.Of(GenieAnswerType.Structured, "请检查日期或日期范围。");
        var now = DateTimeOffset.UtcNow;

        var lectures = (await VisibleEvents(userId).AsNoTracking()
            .Where(item => item.Type == TodoType.Lecture && item.Status == TodoStatus.Published)
            .ToListAsync(cancellationToken))
            .Where(item => (item.DueTime ?? item.StartTime) is DateTimeOffset anchor
                && anchor >= now
                && (range.From is null || anchor >= range.From)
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
        var courses = await _courseMatcher.MatchAsync(userId, question, cancellationToken);
        if (courses.Count == 0)
        {
            return QueryResult.Of(GenieAnswerType.Structured,
                "请告诉我想查哪门课的地点，例如：\"数据库考试在哪里？\"或\"系统分析的教室在哪？\"", null, Array.Empty<GenieAnswerSource>());
        }

        var courseIds = courses.Select(course => course.Id).ToList();
        var now = DateTimeOffset.UtcNow;

        var events = (await CourseEvents(userId, courseIds)
            .Where(item => item.Status == TodoStatus.Published)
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
                return $"· 《{CourseNameOf(item)}》{item.Title}：{FormatTime(anchor!.Value, tzOffsetMinutes)}，{item.Location}";
            })
            .ToList();

        var scheduleLines = await _db.CourseSchedules.AsNoTracking()
            .Where(schedule => schedule.Enrollment.UserId == userId && schedule.Enrollment.IsConfirmed
                && schedule.Enrollment.Status == EnrollmentStatus.Active && courseIds.Contains(schedule.Enrollment.CourseOfferingId))
            .OrderBy(schedule => schedule.DayOfWeek).ThenBy(schedule => schedule.StartPeriod)
            .Take(3)
            .Select(schedule => new
            {
                Name = schedule.Enrollment.DisplayName ?? schedule.Enrollment.CourseOffering.Name,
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

    private Task<QueryResult> AnswerScheduleChangeAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        // 调课类型（ClassChange）已随 Todo 模型对齐 design 移除，当前无调课数据源，直接提示。
        return Task.FromResult(QueryResult.Of(GenieAnswerType.Structured,
            "暂无调课、停课或教室变更信息。", null, Array.Empty<GenieAnswerSource>()));
    }

    private async Task<QueryResult> AnswerTimetableAsync(Guid userId, string question, int tzOffsetMinutes,
        CancellationToken cancellationToken, bool location = false)
    {
        var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
        var now = DateTimeOffset.UtcNow.ToOffset(offset);
        var mentions = await _courseMatcher.FindMentionsAsync(userId, question, cancellationToken);
        var ambiguity = AmbiguousCourses(mentions);
        if (ambiguity.Count > 0)
            return QueryResult.Of(GenieAnswerType.Structured, CourseConflictClarification(ambiguity, "课表"));
        var timeQuestion = WithoutCourseMentions(question, mentions);
        if (location)
            timeQuestion = LocationWords().Replace(timeQuestion, " ");
        var weekMatches = TeachingWeekExpression().Matches(timeQuestion).ToArray();
        var requestedWeeks = weekMatches
            .Select(match => ParseTeachingWeek(match.Groups["number"].Value)).Distinct().ToList();
        int? teachingWeek = requestedWeeks.Count > 0 ? requestedWeeks[0] : null;
        if (requestedWeeks.Any(week => week is < 1 or > 30))
            return QueryResult.Of(GenieAnswerType.Structured, "请输入第 1 至第 30 教学周。");

        var ranges = ParseDateRanges(timeQuestion, tzOffsetMinutes);
        if (ranges.Any(range => range.Invalid))
            return QueryResult.Of(GenieAnswerType.Structured, "请检查日期或日期范围。");
        if (ranges.Sum(range => (range.To!.Value - range.From!.Value).TotalDays) > 210)
            return QueryResult.Of(GenieAnswerType.Structured, "一次课表查询最多覆盖 30 周，请缩小日期范围。");
        var periodMatches = PeriodExpression().Matches(timeQuestion);
        var requestedPeriods = periodMatches.Select(m => m.Groups["no"].Success
            ? ParseTeachingWeek(m.Groups["no"].Value) : 1).Distinct().ToArray();
        if (requestedPeriods.Any(no => !TongjiPeriodTable.Periods.Any(p => p.No == no)))
            return QueryResult.Of(GenieAnswerType.Structured, $"请指定第 1 至第 {TongjiPeriodTable.Periods.Count} 节。");
        if (MentionsUnmatchedCourse(TimetableWords().Replace(PeriodExpression().Replace(timeQuestion, " "), " ")))
            return QueryResult.Unresolved("未匹配到你提到的课程，请核对已选课程的名称或课程代码。");
        var pattern = ContainsAny(timeQuestion, "自定义周", "特殊周") ? WeekPattern.Custom
            : timeQuestion.Contains("单周") ? WeekPattern.Odd
            : timeQuestion.Contains("双周") ? WeekPattern.Even : (WeekPattern?)null;
        var patternOnly = pattern.HasValue && !teachingWeek.HasValue && ranges.Count == 0;
        var nextOffset = NextClassOffset(timeQuestion);
        var nextOnly = nextOffset.HasValue;
        var morningOnly = ContainsAny(timeQuestion, "上午", "早上", "早晨");
        var afternoonOnly = ContainsAny(timeQuestion, "下午", "午后");
        var eveningOnly = ContainsAny(timeQuestion, "晚上", "晚间", "夜间");
        var days = teachingWeek.HasValue || patternOnly
            ? TeachingWeekDays(timeQuestion)
            : (nextOnly && ranges.Count == 0
                // “下下节”要跨到下一个自然周才有第二个课次，因此放宽到 14 天。
                ? new[] { new TimeRange(now, now.AddDays(nextOffset == 2 ? 14 : 7)) }
                : ranges.DefaultIfEmpty()).SelectMany(range => ResolveDays(range, now))
                .DistinctBy(day => day.Date).OrderBy(day => day.Date).ToList();
        var selected = MentionedCourses(mentions).Select(course => course.Id).ToHashSet();
        var weekdays = days.Select(day => day.Weekday).Distinct().ToArray();
        var rows = await PersonalSchedule.ForWeekdaysAsync(_db, userId, weekdays, cancellationToken);

        if (requestedPeriods.Length > 0)
            rows = rows.Where(row => requestedPeriods.Any(no =>
                row.Slot.StartPeriod <= no && no <= row.Slot.EndPeriod)).ToList();

        if (nextOffset is int offsetIndex)
        {
            var upcoming = days.Where(day => day.Date.HasValue)
                .SelectMany(day => PersonalSchedule.OnDate(rows, day.Date!.Value)
                    .Where(row => selected.Count == 0 || selected.Contains(row.CourseId))
                    .Select(row => new { Day = day, Row = row,
                        Start = TongjiPeriodTable.Periods.FirstOrDefault(period => period.No == row.Slot.StartPeriod) }))
                .Where(item => item.Start is not null && item.Row.FirstWeekMonday != default)
                .Where(item => (!morningOnly || item.Start!.Start.Hour < 12)
                    && (!afternoonOnly || item.Start!.Start.Hour is >= 12 and < 18)
                    && (!eveningOnly || item.Start!.Start.Hour >= 18))
                .Select(item => new { item.Row,
                    At = new DateTimeOffset(item.Day.Date!.Value.ToDateTime(item.Start!.Start), offset) })
                .Where(item => item.At > now)
                .OrderBy(item => item.At).ToList();
            if (upcoming.Count >= offsetIndex)
            {
                var next = upcoming[offsetIndex - 1];
                var label = offsetIndex switch
                {
                    1 => "下一节课", 2 => "下下节课", _ => $"接下来第 {offsetIndex} 节课"
                };
                return QueryResult.Of(GenieAnswerType.Structured,
                    $"{label}是{next.At:M月d日 HH:mm}第{next.Row.Slot.StartPeriod}-{next.Row.Slot.EndPeriod}节《{next.Row.Name}》（{next.Row.Slot.Classroom ?? "教室待定"}）。",
                    null, new[] { new GenieAnswerSource("课程表", null, null, true) });
            }
            if (rows.Any(row => row.FirstWeekMonday == default &&
                (selected.Count == 0 || selected.Contains(row.CourseId))))
                return QueryResult.Of(GenieAnswerType.Structured,
                    "缺少学期起始日期，无法确认下一节课。请先导入课表或补充校历。");
            return QueryResult.Of(GenieAnswerType.Structured, offsetIndex == 1
                ? "当前查询范围内没有尚未开始的课程。"
                : $"当前查询范围内只有 {upcoming.Count} 节尚未开始的课，没有下下节。");
        }

        var confirmed = new List<string>();
        var periods = new HashSet<(DateOnly? Date, int? Week, int Weekday, int Period)>();
        var pending = new List<string>();
        var requests = weekMatches.Length > 0
            ? weekMatches.SelectMany((match, index) =>
            {
                var start = match.Index + match.Length;
                var end = index + 1 < weekMatches.Length ? weekMatches[index + 1].Index : timeQuestion.Length;
                var clause = timeQuestion[start..end];
                var clauseHasWeekday = DateExpression().Matches(clause)
                    .Any(item => item.Groups["weekday"].Success);
                return (clauseHasWeekday ? TeachingWeekDays(clause) : days)
                    .Select(day => (Day: day, Week: (int?)ParseTeachingWeek(match.Groups["number"].Value)));
            }).DistinctBy(item => (item.Week, item.Day.Weekday))
            : days.Select(day => (Day: day, Week: (int?)null));
        foreach (var (day, requestedTeachingWeek) in requests)
        {
            var schedules = day.Date is DateOnly date
                ? PersonalSchedule.OnDate(rows, date)
                : rows.Where(row => row.Slot.DayOfWeek == day.Weekday);
            foreach (var row in schedules)
            {
                if (selected.Count > 0 && !selected.Contains(row.CourseId)) continue;
                var schedule = row.Slot;
                if (requestedTeachingWeek is int week && !CourseService.IsActiveInWeek(schedule, week)) continue;
                var slotStart = TongjiPeriodTable.Periods.FirstOrDefault(period => period.No == schedule.StartPeriod)?.Start;
                if ((morningOnly && slotStart?.Hour >= 12)
                    || (afternoonOnly && (slotStart?.Hour < 12 || slotStart?.Hour >= 18))
                    || (eveningOnly && slotStart?.Hour < 18)) continue;
                if (pattern is WeekPattern requestedPattern &&
                    !MatchesWeekPattern(requestedPattern, schedule.StartWeek, schedule.EndWeek, schedule.WeekPattern, schedule.CustomWeeks))
                    continue;

                var label = requestedWeeks.Count > 1 ? $"第 {requestedTeachingWeek} 教学周{day.Label} "
                    : days.Count == 1 ? "" : ranges.Count > 1 && day.Date.HasValue
                    ? $"{day.Date:M月d日} {FormatWeekday(day.Weekday)} " : $"{day.Label} ";
                var line = $"· {label}第{schedule.StartPeriod}-{schedule.EndPeriod}节《{row.Name}》"
                    + $"（{schedule.Classroom ?? "教室待定"}）";
                var slotEnd = TongjiPeriodTable.Periods.FirstOrDefault(period => period.No == schedule.EndPeriod)?.End;
                if (slotStart is TimeOnly start && slotEnd is TimeOnly end)
                    line += $" {start:HH:mm}–{end:HH:mm}";
                if (teachingWeek.HasValue || patternOnly)
                    line += $" [{row.AcademicYear} · {row.Semester}]";
                var needsCalendar = day.Date.HasValue && row.FirstWeekMonday == default;
                if (patternOnly || needsCalendar)
                    line += $" · {FormatScheduleWeeks(schedule.StartWeek, schedule.EndWeek, schedule.WeekPattern, schedule.CustomWeeks)}";
                if (!needsCalendar && !patternOnly)
                    foreach (var period in TongjiPeriodTable.Periods.Where(p => p.No >= schedule.StartPeriod && p.No <= schedule.EndPeriod))
                        periods.Add((day.Date, requestedTeachingWeek, day.Weekday, period.No));
                (needsCalendar ? pending : confirmed).Add(line);
            }
        }

        var heading = patternOnly ? pattern switch
            {
                WeekPattern.Odd => "单周", WeekPattern.Even => "双周", _ => "自定义周"
            }
            : requestedWeeks.Count > 1 ? $"第 {string.Join("、", requestedWeeks)} 教学周"
            : teachingWeek is int number ? $"第 {number} 教学周{(days.Count == 1 ? days[0].Label : "")}"
            : days.Count == 1 ? days[0].Label : string.Join("、", ranges.Select(range =>
                FormatDateRange(range.From!.Value, range.To!.Value, tzOffsetMinutes)).Distinct());
        var filter = string.Join("、", periodMatches.Select(m => m.Value).Distinct());
        if (filter.Length == 0)
            filter = morningOnly ? "上午" : afternoonOnly ? "下午" : eveningOnly ? "晚上" : "";
        if (confirmed.Count == 0 && pending.Count == 0)
            return QueryResult.Of(GenieAnswerType.Structured, $"{heading}{filter}没有课。");
        if (days.Count == 1 && days[0].Date is DateOnly single && !teachingWeek.HasValue && !patternOnly)
            heading = $"{single:M月d日} {FormatWeekday(days[0].Weekday)}"
                + (heading == FormatWeekday(days[0].Weekday) ? "" : $"（{heading}）");
        heading += filter;
        var count = requestedPeriods.Length == 0 && periods.Count > 0 ? $"，覆盖 {periods.Count} 节课" : "";
        var answer = confirmed.Count > 0
            ? $"{heading}共有 {confirmed.Count} 项排课{count}：\n" + string.Join("\n", confirmed)
            : $"{heading}的排课需要确认教学周。";
        if (pending.Count > 0)
            answer += "\n\n以下课程缺少学期起始日期，请按适用周次核对，或直接问「第 3 教学周有什么课」：\n"
                + string.Join("\n", pending);
        if (pending.Count == 0 && !patternOnly && days.Count == 1 && confirmed.Count == 1 && location)
            answer = $"{heading}上课地点与时间\n{confirmed[0]}";
        return QueryResult.Of(GenieAnswerType.Structured, answer, null,
            new[] { new GenieAnswerSource("课程表", null, null, pending.Count == 0) });
    }

    private async Task<List<CourseCalendar>> EnrolledCalendarsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var entries = await _db.Enrollments.AsNoTracking()
            .Where(enrollment => enrollment.UserId == userId && enrollment.IsConfirmed
                && enrollment.Status == EnrollmentStatus.Active)
            .Select(enrollment => new CourseCalendar(enrollment.CourseOfferingId, enrollment.CourseOffering.AcademicYear,
                enrollment.CourseOffering.Semester, null))
            .ToListAsync(cancellationToken);
        var termDates = await PersonalSchedule.CalendarDatesAsync(_db, userId, cancellationToken);
        return entries.Select(entry =>
        {
            var term = PersonalSchedule.TermKey(entry.AcademicYear, entry.Semester);
            return termDates.TryGetValue(term, out var firstWeekMonday)
                ? entry with { FirstWeekMonday = firstWeekMonday }
                : entry;
        }).ToList();
    }

    // ---------------------------------------------------------------- 工具方法

    /// <summary>
    /// 用户可见事件（与 TodoService.VisibleQuery 同语义）：
    /// 校园公开 / 本人所有 / 已加入课程的课程事件。
    /// </summary>
    private IQueryable<Todo> VisibleEvents(Guid userId)
    {
        return _db.Todos.Where(item =>
            item.Scope == EventScope.Campus
            || item.OwnerUserId == userId
            || (item.CourseOfferingId != null
                && _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                    && enrollment.CourseOfferingId == item.CourseOfferingId
                    && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active)));
    }

    // 课程通知直接关联公共课程，个人待办通过本人的选课关系关联。
    private IQueryable<Todo> CourseEvents(Guid userId, List<Guid> courseIds)
    {
        var query = VisibleEvents(userId).AsNoTracking()
            .Include(item => item.CourseOffering)
            .Include(item => item.LinkedEnrollment).ThenInclude(e => e!.CourseOffering);
        if (courseIds.Count == 0) return query;
        return query.Where(item =>
            (item.CourseOfferingId.HasValue && courseIds.Contains(item.CourseOfferingId.Value)) ||
            (item.LinkedEnrollment != null && courseIds.Contains(item.LinkedEnrollment.CourseOfferingId)));
    }

    private static Guid? CourseIdOf(Todo item) => item.LinkedEnrollment?.CourseOfferingId ?? item.CourseOfferingId;

    private static string CourseNameOf(Todo item) => item.LinkedEnrollment?.DisplayName
        ?? item.LinkedEnrollment?.CourseOffering.Name ?? item.CourseOffering?.Name ?? "（课程未关联）";

    private static IReadOnlyList<GenieAnswerSource> BuildSources(IEnumerable<Todo> events)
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

    private static readonly string[] CourseNoiseWords =
    {
        "最近", "近期", "目前", "现在", "未来", "什么时候", "啥时候", "何时", "时间", "日期", "安排",
        "有什么", "有哪些", "还剩", "剩下", "哪些", "什么", "哪门", "哪个", "每门", "所有", "全部",
        "这门课", "那门课", "哪门课", "这门", "那门", "该课程", "本课程", "各门课", "各科", "课程",
        "我们", "我", "你们", "你", "请问", "帮忙", "帮我", "查一下", "看看", "一下",
        "要去听", "听哪几门", "上哪几门", "哪几门", "要去", "去听", "东西得交", "东西要交", "得交", "要上交", "需要", "要交", "要做", "提交", "截止", "到期", "作业", "任务", "还有", "已经", "快要",
        "多少", "几个", "几项", "几点", "哪天", "列出", "最早", "最近的", "最晚", "分别", "各自", "以及",
        "未完成", "没完成", "没交", "尚未", "未交", "待交",
        "和", "与", "及", "或", "到", "至", "都", "是", "在", "会", "能", "可以", "课", "交",
        "的", "了", "吗", "呢", "啊", "呀", "有", "请", "查", "看", "帮", "只", "不", "还"
    };

    private static string WithoutCourseMentions(string question, IReadOnlyList<CourseMention> mentions)
    {
        var text = question.ToCharArray();
        foreach (var mention in mentions)
            Array.Fill(text, ' ', mention.Start, mention.Length);
        return new string(text);
    }

    private static List<DdlScope> DdlScopes(string timeQuestion, IReadOnlyList<CourseMention> mentions,
        IReadOnlyList<TimeRange> ranges)
    {
        if (mentions.Count < 2 || ranges.Count < 2) return new();
        var separators = DdlClauseSeparator().Matches(timeQuestion);
        var scopes = new List<DdlScope>();
        var start = 0;
        for (var index = 0; index <= separators.Count; index++)
        {
            var end = index < separators.Count ? separators[index].Index : timeQuestion.Length;
            var courses = MentionedCourses(mentions.Where(mention => mention.Start >= start && mention.Start < end));
            var clauseRanges = ranges.Where(range => range.StartIndex >= start && range.StartIndex < end).ToList();
            // 只有课程或只有日期时，条件由整句共享。纯问句和标点不改变已有的配对。
            if ((courses.Count == 0) != (clauseRanges.Count == 0))
                return new();
            if (courses.Count > 0)
                scopes.Add(new DdlScope(courses.Select(course => course.Id).ToList(), clauseRanges));
            if (index < separators.Count)
                start = end + separators[index].Length;
        }
        return scopes;
    }

    private static bool MentionsUnmatchedCourse(string question)
    {
        var words = DateExpression().Replace(question, " ");
        words = TeachingWeekExpression().Replace(words, " ");
        words = EnglishDdlWords().Replace(words, " ");
        foreach (var word in CourseNoiseWords.OrderByDescending(word => word.Length))
            words = words.Replace(word, " ", StringComparison.OrdinalIgnoreCase);
        return CourseText().IsMatch(words);
    }

    private static List<(Guid Id, string Name)> MentionedCourses(IEnumerable<CourseMention> mentions)
        => mentions.SelectMany(mention => mention.Courses).DistinctBy(course => course.Id).ToList();

    private static List<(Guid Id, string Name)> AmbiguousCourses(IReadOnlyList<CourseMention> mentions)
        => MentionedCourses(mentions.Where(mention => mention.Courses.Count > 1));

    private static string FormatCourses(IEnumerable<(Guid Id, string Name)> courses)
        => string.Join("、", courses.Select(course => $"《{course.Name}》"));

    private static string FormatDateRange(DateTimeOffset from, DateTimeOffset to, int tzOffsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
        var start = from.ToOffset(offset).Date;
        var end = to.ToOffset(offset).Date.AddDays(-1);
        return start == end ? $"{start:M月d日}" : $"{start:M月d日}至{end:M月d日}";
    }

    /// <summary>
    /// 识别不出课程时的反问：列出已加入的课程，避免问题落到全部课程上
    /// （否则问"高数考试"会把其它科目的考试一起答出来）。
    /// </summary>
    private static string CourseClarification(IReadOnlyList<(Guid Id, string Name)> enrolled, string topic)
    {
        if (enrolled.Count == 0)
            return $"你还没有加入任何课程，加入后才能查询{topic}安排。";

        var names = string.Join("、", enrolled.Select(course => $"《{course.Name}》"));
        return $"你想查哪门课的{topic}？你已加入：{names}。\n例如：「{enrolled[0].Name}{topic}什么时候？」";
    }

    /// <summary>同时命中多门课程时的反问：避免把多门课的内容混在一起回答。</summary>
    private static string CourseConflictClarification(IReadOnlyList<(Guid Id, string Name)> matched, string topic)
    {
        var names = string.Join("、", matched.Select(course => $"《{course.Name}》"));
        return $"有一个课程名称可能对应多门课：{names}。\n请提供完整课程名或课程代码，说明想查哪门课的{topic}。";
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
    {
        var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
        var local = time.ToOffset(offset);
        var delta = (local.Date - DateTimeOffset.UtcNow.ToOffset(offset).Date).Days;
        var relative = delta switch { 0 => "今天", 1 => "明天", 2 => "后天", > 2 => $"{delta} 天后", _ => "已过" };
        return $"{local:M月d日 HH:mm}（{FormatWeekday(IsoWeekday(local.DayOfWeek))}，{relative}）";
    }

    private static string FormatWeekday(int dayOfWeek) => dayOfWeek switch
    {
        1 => "周一", 2 => "周二", 3 => "周三", 4 => "周四", 5 => "周五", 6 => "周六", _ => "周日"
    };

    /// <summary>
    /// 把时间范围展开成需要查询的星期集合：单日返回一天，整周（这周/下周）返回 7 天，
    /// 避免"这周有什么课"只查范围首日。
    /// </summary>
    private static List<ScheduleDay> ResolveDays(TimeRange range, DateTimeOffset now)
    {
        var start = range.From ?? now;
        var end = range.To ?? start.AddDays(1);
        var span = (end.Date - start.Date).Days;
        return Enumerable.Range(0, span).Select(index =>
        {
            var date = start.AddDays(index);
            var weekday = IsoWeekday(date.DayOfWeek);
            var label = span == 1 ? SingleDayLabel(date, now, weekday)
                : span > 7 ? $"{date:M月d日} {FormatWeekday(weekday)}" : FormatWeekday(weekday);
            return new ScheduleDay(DateOnly.FromDateTime(date.Date), weekday, label);
        }).ToList();
    }

    // 周一为 1，周日为 7。课表和作业共用闭区间，只有范围连接词才补齐中间的日期。
    private static IEnumerable<(int First, int Last)> TeachingWeekIntervals(string question)
    {
        var days = DateExpression().Matches(question).Where(m => m.Groups["weekday"].Success).ToArray();
        if (days.Length == 0) yield return (1, 7);
        for (var i = 0; i < days.Length; i++)
        {
            var first = WeekdayNumber(days[i].Groups["weekday"].Value);
            var last = first;
            if (i + 1 < days.Length && IsRange(question, days[i], days[i + 1]))
            {
                var end = WeekdayNumber(days[i + 1].Groups["weekday"].Value);
                if (end >= first)
                {
                    last = end;
                    i++;
                }
            }
            yield return (first, last);
        }
    }

    private static List<ScheduleDay> TeachingWeekDays(string question) =>
        TeachingWeekIntervals(question)
            .SelectMany(span => Enumerable.Range(span.First, span.Last - span.First + 1))
            .Distinct().Order().Select(day => new ScheduleDay(null, day, FormatWeekday(day))).ToList();

    private static bool IsRange(string question, Match first, Match second) =>
        question[(first.Index + first.Length)..second.Index].Trim() is "至" or "到" or "～" or "~" or "—";

    private static string FormatScheduleWeeks(int start, int end, WeekPattern pattern, string? customWeeks)
    {
        var weeks = start == end ? $"第 {start} 周" : $"第 {start}–{end} 周";
        return pattern switch
        {
            WeekPattern.Odd => $"{weeks}的单周",
            WeekPattern.Even => $"{weeks}的双周",
            WeekPattern.Custom => $"{weeks}中的自定义周（{string.Join("、", CourseService.ParseCustomWeeks(customWeeks))}）",
            _ => weeks
        };
    }

    private static bool MatchesWeekPattern(WeekPattern requested, int start, int end, WeekPattern pattern, string? customWeeks)
    {
        if (requested == WeekPattern.Custom) return pattern == WeekPattern.Custom;
        var parity = requested == WeekPattern.Odd ? 1 : 0;
        return Enumerable.Range(start, Math.Max(0, end - start + 1))
            .Any(week => week % 2 == parity && CourseService.IsActiveInWeek(start, end, pattern, customWeeks, week));
    }

    private static int ParseTeachingWeek(string number)
    {
        if (int.TryParse(number, out var week)) return week;
        var digits = "零一二三四五六七八九";
        var tens = number.IndexOf('十');
        if (tens < 0) return number.Length == 1 ? digits.IndexOf(number[0]) : 0;
        return (tens == 0 ? 1 : digits.IndexOf(number[0])) * 10
            + (tens == number.Length - 1 ? 0 : digits.IndexOf(number[^1]));
    }

    private static string SingleDayLabel(DateTimeOffset date, DateTimeOffset now, int weekday)
    {
        return (date.Date - now.Date).Days switch
        {
            0 => "今天",
            1 => "明天",
            2 => "后天",
            3 => "大后天",
            _ => FormatWeekday(weekday)
        };
    }

    private static string Truncate(string text, int maxLength)
        => text.Length <= maxLength ? text : text[..maxLength] + "…";

    private static bool ContainsAny(string text, params string[] keywords)
        => keywords.Any(keyword => text.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    internal static bool HasScheduleTime(string question)
        => DateExpression().IsMatch(question) || TeachingWeekExpression().IsMatch(question) || AsksForPeriod(question)
            || ContainsAny(question, "单周", "双周", "自定义周", "特殊周");

    // “下下节/再下一节”指从当前时刻起的第二个课次，必须先于“下节课”判断。
    private static int? NextClassOffset(string question)
        => ContainsAny(question, "下下节课", "下下节", "再下一节课", "再下一节") ? 2
            : ContainsAny(question, "下节课", "下一节", "next class") ? 1 : null;

    private static TimeRange ParseTimeRange(string question, int tzOffsetMinutes)
        => ParseDateRanges(question, tzOffsetMinutes).FirstOrDefault();

    private static IReadOnlyList<TimeRange> ParseDateRanges(string question, int tzOffsetMinutes)
    {
        var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
        var now = DateTimeOffset.UtcNow.ToOffset(offset);
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, offset);

        var ranges = new List<TimeRange>();
        var matches = DateExpression().Matches(question);
        DateTimeOffset? inheritedWeek = null;
        for (var index = 0; index < matches.Count; index++)
        {
            var first = matches[index];
            var start = ResolveDateExpression(first, today, inheritedWeek);
            // “下周三和周五”共享周限定词，独立的日期或相对日期结束这种继承。
            if (!first.Groups["weekday"].Success)
                inheritedWeek = null;
            else if (first.Groups["week"].Success)
                inheritedWeek = start.From;
            if (index + 1 < matches.Count)
            {
                var second = matches[index + 1];
                if (IsRange(question, first, second))
                {
                    // “下周三到周五”里的周五沿用起始日期所在的自然周。
                    var end = ResolveDateExpression(second, today,
                        first.Groups["weekday"].Success ? start.From : null);
                    start = start.From is DateTimeOffset from && end.To is DateTimeOffset to && to > from
                        ? new TimeRange(from, to) : new TimeRange(null, null, Invalid: true);
                    index++;
                }
            }
            ranges.Add(start with { StartIndex = first.Index });
        }
        return ranges;
    }

    private static TimeRange ResolveDateExpression(Match match, DateTimeOffset today, DateTimeOffset? inheritedWeek = null)
    {
        if (match.Groups["month"].Success)
        {
            var year = match.Groups["year"].Success ? int.Parse(match.Groups["year"].Value) : today.Year;
            var month = int.Parse(match.Groups["month"].Value);
            var day = int.Parse(match.Groups["day"].Value);
            if (year < 1 || year >= 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month))
                return new TimeRange(null, null, Invalid: true);
            var date = new DateTimeOffset(year, month, day, 0, 0, 0, today.Offset);
            return new TimeRange(date, date.AddDays(1));
        }

        var relative = match.Groups["relative"].Value;
        if (relative.Length > 0)
        {
            var delta = relative switch { "大后天" => 3, "后天" => 2, "明天" or "明日" => 1, _ => 0 };
            var date = today.AddDays(delta);
            return new TimeRange(date, date.AddDays(1));
        }
        var currentWeekday = IsoWeekday(today.DayOfWeek);
        var week = match.Groups["week"].Value;
        var monday = today.AddDays(1 - currentWeekday + (week.StartsWith('下') ? 7 : 0));
        if (!match.Groups["weekday"].Success) return new TimeRange(monday, monday.AddDays(7));
        var weekday = WeekdayNumber(match.Groups["weekday"].Value);
        var target = week.Length > 0 ? monday.AddDays(weekday - 1)
            : inheritedWeek is DateTimeOffset previous ? previous.AddDays(weekday - IsoWeekday(previous.DayOfWeek))
            : today.AddDays((weekday - currentWeekday + 7) % 7);
        return new TimeRange(target, target.AddDays(1));
    }

    private static int IsoWeekday(DayOfWeek weekday) => ((int)weekday + 6) % 7 + 1;

    private static int WeekdayNumber(string chinese) => chinese switch
    {
        "一" => 1, "二" => 2, "三" => 3, "四" => 4, "五" => 5, "六" => 6, _ => 7
    };

    [GeneratedRegex(@"(?:(?<year>[0-9]{4})-(?<month>[0-9]{1,2})-(?<day>[0-9]{1,2})|(?:(?<year>[0-9]{4})年\s*)?(?<month>[0-9]{1,2})月\s*(?<day>[0-9]{1,2})[日号]|(?<relative>大后天|今天|今日|明天|明日|后天)|(?:(?<week>[本这下](?:周|星期|礼拜))(?<weekday>[一二三四五六日天])?|(?:周|星期|礼拜)(?<weekday>[一二三四五六日天])))")]
    private static partial Regex DateExpression();

    [GeneratedRegex(@"第\s*(?<number>[0-9一二三四五六七八九十零]{1,3})\s*(?:教学)?周")]
    private static partial Regex TeachingWeekExpression();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:ddl|deadlines?|due|what|when|are|is|do|i|my|have|any|all|assignments?|tasks?|this|next|week|today|tomorrow|upcoming|please)(?![A-Za-z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex EnglishDdlWords();

    [GeneratedRegex(@"[\p{L}\p{Nd}]{2,}")]
    private static partial Regex CourseText();

    [GeneratedRegex(@"下下节课|下下节|再下一节课|再下一节|下节课|下一节|课程表|课表|自定义周|特殊周|单周|双周|重修课|有没有课|几节课|上课|有啥课|上午|下午|晚上|早上|早晨|午后|晚间|夜间|next class", RegexOptions.IgnoreCase)]
    private static partial Regex TimetableWords();

    [GeneratedRegex("在哪里|在哪儿|在哪|去哪间教室|哪间教室|哪个教室|哪栋楼|教室|地点|位置|几楼|where", RegexOptions.IgnoreCase)]
    private static partial Regex LocationWords();

    [GeneratedRegex("以及|和|与|[、，,；;]")]
    private static partial Regex DdlClauseSeparator();

    private readonly record struct TimeRange(DateTimeOffset? From, DateTimeOffset? To, bool Invalid = false, int StartIndex = 0);
    private sealed record DdlScope(IReadOnlyList<Guid> CourseIds, IReadOnlyList<TimeRange> Ranges);
    private readonly record struct ScheduleDay(DateOnly? Date, int Weekday, string Label);
    private sealed record CourseCalendar(Guid CourseId, string AcademicYear, string Semester, DateOnly? FirstWeekMonday);

    private sealed class QueryResult
    {
        public GenieAnswerType AnswerType { get; }
        public string Answer { get; set; }
        public Guid? EventId { get; }
        public IReadOnlyList<GenieAnswerSource> Sources { get; }
        public bool WasAnswered { get; }
        public double? Confidence { get; }
        public bool UsedModel { get; }
        public bool NeedsParsing { get; private init; }
        public static QueryResult Unresolved(string message) =>
            new(GenieAnswerType.Structured, message, null, Array.Empty<GenieAnswerSource>()) { NeedsParsing = true };

        public QueryResult(GenieAnswerType answerType, string answer, Guid? eventId,
            IReadOnlyList<GenieAnswerSource> sources, bool wasAnswered = false,
            double? confidence = null, bool usedModel = false)
        {
            AnswerType = answerType;
            Answer = answer;
            EventId = eventId;
            Sources = sources;
            WasAnswered = wasAnswered;
            Confidence = confidence;
            UsedModel = usedModel;
        }

        public static QueryResult Of(GenieAnswerType answerType, string answer,
            Guid? eventId = null, IReadOnlyList<GenieAnswerSource>? sources = null)
            => new(answerType, answer, eventId, sources ?? Array.Empty<GenieAnswerSource>(),
                wasAnswered: answerType == GenieAnswerType.Structured);

        public static QueryResult Concept(string answer, IReadOnlyList<GenieAnswerSource> sources,
            bool wasAnswered, double confidence, bool usedModel)
            => new(GenieAnswerType.Concept, answer, null, sources, wasAnswered, confidence, usedModel);

        /// <summary>超出已接入数据范围时的模型通用回答，明确标记为使用模型且非校园事实。</summary>
        public static QueryResult General(string answer)
            => new(GenieAnswerType.General, answer, null, Array.Empty<GenieAnswerSource>(),
                wasAnswered: true, usedModel: true);
    }
}
