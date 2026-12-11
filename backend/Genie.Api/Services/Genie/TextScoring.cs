using System.Text.RegularExpressions;

namespace Genie.Api.Services.Genie;

/// <summary>
/// 轻量文本评分工具（SQLite 阶段无向量检索，采用字符 2-gram 关键词匹配；
/// 切换 PostgreSQL + pgvector 后可由 IConceptRetriever 的向量实现替换）。
/// </summary>
public static partial class TextScoring
{
    private static readonly HashSet<string> EnglishStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "and", "are", "be", "can", "could", "does", "explain", "for", "how", "i", "in",
        "is", "it", "of", "or", "please", "should", "the", "this", "to", "what", "when", "where",
        "which", "why", "with", "you"
    };

    // 英文按词匹配，避免不相关的术语因共享字母片段而命中；连续汉字仍用 2-gram。
    public static IReadOnlySet<string> SearchTerms(string text)
    {
        var terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in SearchTokenRegex().Matches(text))
        {
            if (char.IsAscii(match.Value[0]))
            {
                if (!EnglishStopWords.Contains(match.Value))
                    terms.Add(match.Value);
            }
            else
            {
                terms.UnionWith(Bigrams(match.Value));
            }
        }
        return terms;
    }

    [GeneratedRegex(@"[a-zA-Z0-9]+|[\u3400-\u9fff]+")]
    private static partial Regex SearchTokenRegex();

    /// <summary>
    /// 提取文本的 2-gram 集合（连续两个字母/数字/汉字）。
    /// </summary>
    public static IReadOnlySet<string> Bigrams(string text)
    {
        var chars = text.Where(char.IsLetterOrDigit).ToArray();
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i + 1 < chars.Length; i++)
            result.Add($"{chars[i]}{chars[i + 1]}");
        return result;
    }

    /// <summary>
    /// 两条内容的大图相似度（Jaccard）。
    /// </summary>
    public static double Jaccard(IReadOnlySet<string> first, IReadOnlySet<string> second)
    {
        if (first.Count == 0 && second.Count == 0)
            return 0;
        var intersection = first.Count(second.Contains);
        var union = first.Count + second.Count - intersection;
        return union == 0 ? 0 : (double)intersection / union;
    }

    /// <summary>
    /// 新鲜度衰减：180 天半衰（0~1）。
    /// </summary>
    public static double Freshness(DateTime createdAt, DateTime now)
        => Math.Exp(-Math.Max(0, (now - createdAt).TotalDays) / 180.0);

    /// <summary>
    /// 将文本切分为句子（中英文句末标点 + 换行）。
    /// </summary>
    public static IReadOnlyList<string> Sentences(string text)
        => text.Split(new[] { '。', '！', '？', '；', '!', '?', ';', '\n', '\r' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(sentence => sentence.Length > 0)
            .ToList();
}
