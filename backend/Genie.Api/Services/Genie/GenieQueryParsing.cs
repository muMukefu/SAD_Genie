using Genie.Api.Enums;
using System.Text.RegularExpressions;

namespace Genie.Api.Services.Genie;

public partial class GenieQueryService
{
    // 明确点名但未选的课程应直接澄清，不能让模型改成全课表。
    [GeneratedRegex(@"^(?:今天|明天|后天|大后天|今日|明日)?[\p{L}\d]{2,16}(?:有课吗|有没有课|的作业|的DDL|有啥课)[?？]?$", RegexOptions.IgnoreCase)]
    private static partial Regex NamedCourseQuestion();

    [GeneratedRegex(@"早[八8]|第\s*(?<no>[0-9一二三四五六七八九十零]{1,3})\s*节")]
    private static partial Regex PeriodExpression();

    internal static bool AsksForPeriod(string question) => PeriodExpression().IsMatch(question);

    private static string NormalizeSpokenDate(string text) => text
        .Replace("今儿个", "今天").Replace("明儿个", "明天")
        .Replace("明儿", "明天").Replace("今儿", "今天").Replace("后儿", "后天")
        .Replace("明早", "明天早上").Replace("明晚", "明天晚上")
        .Replace("今早", "今天早上").Replace("今晚", "今天晚上")
        .Replace("两天后", "后天").Replace("三天后", "大后天");

    // 模型只能选择原文片段。所有课程按当前用户的选课重新解析，所有日期走同一套本地日历。
    private async Task<string?> ValidatePlanAsync(Guid userId, string question,
        GenieChatModelClient.QueryPlan plan, CancellationToken ct)
    {
        if (plan.Intent is GenieIntent.ConceptQuery or GenieIntent.ScheduleChangeQuery)
            return question;

        var mentions = await _courseMatcher.FindMentionsAsync(userId, question, ct);
        var original = WithoutCourseMentions(question, mentions);
        var dates = DateExpression().Matches(original).Select(m => m.Value).ToArray();
        var requested = plan.Scopes.Select(s => s.Date).Where(d => !string.IsNullOrWhiteSpace(d)).ToArray();
        if (requested.Any(d => !question.Contains(d!, StringComparison.Ordinal))
            || !dates.Distinct().SequenceEqual(requested.Distinct()))
            return null;
        // 不拆分区间或教学周，防止把连续范围变成两个离散日期。
        if (TeachingWeekExpression().IsMatch(original) || ContainsAny(original, "单周", "双周", "特殊周", "自定义周")
            || dates.Length > 1 && ContainsAny(original, "到", "至", "~", "～", "—"))
            return question;

        var courses = plan.Scopes.Select(s => s.Course).Where(c => !string.IsNullOrWhiteSpace(c)).ToArray();
        if (courses.Any(c => !question.Contains(c!, StringComparison.OrdinalIgnoreCase))) return null;
        var expected = mentions.Select(m => question.Substring(m.Start, m.Length)).ToArray();
        if (!expected.Distinct().SequenceEqual(courses.Distinct())) return null;
        if (courses.Length == 0 && plan.Intent is GenieIntent.NextClass or GenieIntent.UpcomingDDL or GenieIntent.LocationQuery)
        {
            // 没有匹配到已选课程时，不允许模型把未知课程变成“全部课程”。
            return question;
        }
        if (plan.Scopes.Length == 0 || plan.Intent == GenieIntent.LectureQuery) return question;
        if (plan.Scopes.Length > 1)
        {
            // 仅在每个分句都能核对日期与课程时重建配对，拒绝交换顺序或漏掉课程。
            var clauses = DdlClauseSeparator().Split(question)
                .Where(part => dates.Any(part.Contains) || expected.Any(part.Contains)).ToArray();
            if (plan.Intent != GenieIntent.UpcomingDDL || plan.Scopes.Length != clauses.Length
                || plan.Scopes.Length != dates.Length || dates.Length != mentions.Count) return question;
            for (var i = 0; i < clauses.Length; i++)
                if (plan.Scopes[i].Date != dates[i] || plan.Scopes[i].Course != expected[i]
                    || !clauses[i].Contains(dates[i]) || !clauses[i].Contains(expected[i])) return null;
            return string.Join("和", plan.Scopes.Select(s => $"{s.Date} {s.Course}"));
        }
        if (dates.Length > 1 || mentions.Count > 1 || DdlClauseSeparator().IsMatch(original)
            && MentionsUnmatchedCourse(TimetableWords().Replace(original, " "))) return question;
        var scope = plan.Scopes[0];
        var time = string.Join(" ", new[] { "上午", "下午", "早上", "晚上", "下节课", "下一节" }
            .Where(original.Contains));
        var periods = string.Join(" ", PeriodExpression().Matches(original).Select(m => m.Value));
        return $"{scope.Date} {time} {periods} {scope.Course}";
    }
}
