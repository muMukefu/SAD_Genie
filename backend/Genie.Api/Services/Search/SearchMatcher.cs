using System.Text;
using System.Text.RegularExpressions;
using Genie.Api.DTOs.Community;
using Genie.Api.Services.Genie;

namespace Genie.Api.Services.Search;

internal readonly record struct SearchMatch(SearchMatchType Type, double? Similarity);

internal sealed class SearchMatcher
{
    private const double MinimumCoverage = 0.5;
    private static readonly string[][] Groups =
    [
        ["ddl", "作业", "截止", "提交期限", "交作业"],
        ["考试", "测验"],
        ["高数", "高等数学"],
        ["线代", "线性代数"],
        ["大物", "大学物理"],
        ["sad", "系统分析与设计"],
        ["db", "数据库", "数据库原理"],
        ["计网", "计算机网络"],
        ["操系", "操作系统"],
        ["期末考", "期末考试", "期末测验"],
        ["ppt", "课件", "演示文稿"]
    ];

    private readonly string key;
    internal string NormalizedQuery => key;
    // 用原始输入判断是否有可检索内容：全角符号（如 ＋）经 FormKC 会变成 ASCII 标点，
    // 但用户确实可能用它检索，因此不能按折叠后的结果归类。
    // 纯空白（去除首尾空白后为空）由控制器返回 400，纯标点在这里返回空结果。
    internal bool HasSearchableContent { get; }
    private readonly string[] aliases;
    private readonly IReadOnlySet<string> terms;

    // 可能被 FormKC 折叠（全角字母、全角符号）或 SQL 侧无法正确折叠大小写的字符（重音字母、emoji）。
    private const string FoldableText = "[^ -~㐀-鿿，。！？、：；“”（）\r\n\t]";

    // SQL 只做宽松初筛，必须不能比内存匹配更严格：
    // 命中任意片段、分词或整段字面量即可，另外还包含“文本里有可被 FormKC 折叠、
    // 或 SQL 侧无法正确折叠大小写的字符”这一兜底分支。
    // 片段与分词只含字母、数字、汉字，可直接拼进正则；没有这类字符时按空白拆开逐段转义，
    // 避免连续空格、全角符号或重音字母在 SQL 侧被排除。
    internal string CandidatePattern()
    {
        var fragments = aliases.Prepend(key)
            .SelectMany(text => Regex.Matches(text, @"[a-z0-9\u3400-\u9fff]+").Select(match => match.Value))
            .Distinct().ToArray();
        var tokens = (terms.Count >= 2 ? fragments.Concat(terms) : fragments).Distinct().ToArray();
        if (tokens.Length == 0)
            tokens = aliases.Prepend(key)
                .SelectMany(text => text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Distinct(StringComparer.Ordinal)
                .Select(Regex.Escape).ToArray();
        return string.Join("|", tokens.Append(FoldableText));
    }

    public SearchMatcher(string query)
    {
        HasSearchableContent = query.Any(c => !char.IsWhiteSpace(c) && !char.IsPunctuation(c));
        key = Normalize(query);
        // 替换短语中的别名，保留其他限定词，例如“高数考试”可命中“高等数学考试”。
        aliases = Groups.SelectMany(group => group
            .Where(word => Contains(key, word))
            .SelectMany(word => group.Select(alias => key.Replace(word, alias))))
            .Where(alias => alias != key).Distinct().ToArray();
        terms = TextScoring.SearchTerms(key);
    }

    private static string Normalize(string value) =>
        Regex.Replace(value.Normalize(NormalizationForm.FormKC).Trim().ToLowerInvariant(), @"\s+", " ");

    private static bool Contains(string text, string word)
    {
        if (!text.Contains(word, StringComparison.Ordinal)) return false;
        if (!word.All(char.IsAsciiLetterOrDigit)) return true;
        return Regex.IsMatch(text, $@"(?<![a-z0-9]){word}(?![a-z0-9])");
    }

    /// <summary>
    /// 标题、课程标签（名称或课程号）或正文直接包含标准化后的查询时判为完全匹配，
    /// 同义词替换或按查询词覆盖率召回判为相似匹配并给出 0–1 的相似度。
    /// 课程标签命中即算完全匹配是有意设计：按课程名检索时，该课程的讨论都属于用户要找的范围，
    /// 即使标题和正文没有重复课程名。该规则由 CommunitySearchTests 固定。
    /// </summary>
    public SearchMatch? Match(string title, string body, IEnumerable<string> tags)
    {
        var best = 0d;
        bool Check(string raw, double weight)
        {
            var text = Normalize(raw);
            if (Contains(text, key)) return true;
            if (weight <= best) return false;

            // 按查询词覆盖率评分，长正文不会因无关词多而被稀释。
            if (aliases.Any(alias => Contains(text, alias)))
                best = Math.Max(best, weight * 0.95);
            else if (terms.Count >= 2)
            {
                var words = TextScoring.SearchTerms(text);
                var coverage = (double)terms.Count(words.Contains) / terms.Count;
                if (coverage >= MinimumCoverage)
                    best = Math.Max(best, weight * coverage);
            }
            return false;
        }

        if (Check(title, 1) || tags.Any(tag => Check(tag, 0.9)) || Check(body, 0.8))
            return new(SearchMatchType.Exact, null);
        return best > 0 ? new(SearchMatchType.Similar, Math.Round(best, 3)) : null;
    }

    /// <summary>
    /// 只判断完全匹配，语义与 <see cref="Match"/> 的 Exact 分支一致。
    /// 结果已能填满 limit 但完全匹配不足时，用它跳过同义词替换和 2-gram 覆盖率计算，
    /// 同时仍然遍历全部候选，保证排在后面的完全匹配不会被漏掉。
    /// </summary>
    internal bool IsExact(string title, string body, IEnumerable<string> tags) =>
        Contains(Normalize(title), key) ||
        tags.Any(tag => Contains(Normalize(tag), key)) ||
        Contains(Normalize(body), key);
}
