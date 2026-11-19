namespace Genie.Api.Services.Genie;

public record ConfidenceBreakdown(
    double CourseMatch,
    double RetrievalRelevance,
    double SourceCoverage,
    double SourceFreshness,
    double SourceAgreement,
    double Total);

public interface IConfidenceCalculator
{
    /// <summary>
    /// 五项加权评分（权重来自配置 Genie:ConceptWeights，自动归一化）：
    /// 课程匹配度、检索相关性、引用覆盖度、资料新鲜度、资料一致性。
    /// </summary>
    ConfidenceBreakdown Calculate(string question, IReadOnlyList<RetrievedPost> posts, bool courseMatched);
}

public class WeightedConfidenceCalculator : IConfidenceCalculator
{
    private const double DefaultCourseMatch = 0.20;
    private const double DefaultRetrievalRelevance = 0.25;
    private const double DefaultSourceCoverage = 0.15;
    private const double DefaultSourceFreshness = 0.15;
    private const double DefaultSourceAgreement = 0.25;

    private readonly double _weightCourseMatch;
    private readonly double _weightRetrievalRelevance;
    private readonly double _weightSourceCoverage;
    private readonly double _weightSourceFreshness;
    private readonly double _weightSourceAgreement;

    public WeightedConfidenceCalculator(IConfiguration configuration)
    {
        var weights = ReadWeights(configuration);
        var sum = weights.Sum();
        if (sum <= 0)
        {
            weights = new[]
            {
                DefaultCourseMatch, DefaultRetrievalRelevance, DefaultSourceCoverage,
                DefaultSourceFreshness, DefaultSourceAgreement
            };
            sum = weights.Sum();
        }

        _weightCourseMatch = weights[0] / sum;
        _weightRetrievalRelevance = weights[1] / sum;
        _weightSourceCoverage = weights[2] / sum;
        _weightSourceFreshness = weights[3] / sum;
        _weightSourceAgreement = weights[4] / sum;
    }

    public ConfidenceBreakdown Calculate(string question, IReadOnlyList<RetrievedPost> posts, bool courseMatched)
    {
        var courseMatch = courseMatched ? 1.0 : 0.0;

        var retrievalRelevance = posts.Count > 0 ? posts.Max(post => post.RelevanceScore) : 0.0;

        // 引用覆盖度：至少 3 条相关内容得满分
        var sourceCoverage = Math.Min(1.0, posts.Count / 3.0);

        // 资料新鲜度：取检索结果中最新鲜的一条
        var sourceFreshness = posts.Count > 0
            ? posts.Max(post => TextScoring.Freshness(post.CreatedAt, DateTime.Now))
            : 0.0;

        // 资料一致性：前 3 条内容两两 Jaccard 的平均；不足 2 条为 0（单条内容不足以佐证）
        var sourceAgreement = CalculateAgreement(posts.Take(3).ToList());

        var total = _weightCourseMatch * courseMatch
            + _weightRetrievalRelevance * retrievalRelevance
            + _weightSourceCoverage * sourceCoverage
            + _weightSourceFreshness * sourceFreshness
            + _weightSourceAgreement * sourceAgreement;

        return new ConfidenceBreakdown(
            Math.Round(courseMatch, 4),
            Math.Round(retrievalRelevance, 4),
            Math.Round(sourceCoverage, 4),
            Math.Round(sourceFreshness, 4),
            Math.Round(sourceAgreement, 4),
            Math.Round(total, 4));
    }

    private static double CalculateAgreement(IReadOnlyList<RetrievedPost> posts)
    {
        if (posts.Count < 2)
            return 0.0;

        var bigramSets = posts
            .Select(post => TextScoring.Bigrams(post.Title + post.Content))
            .ToList();
        var similarities = new List<double>();
        for (var i = 0; i < bigramSets.Count; i++)
        {
            for (var j = i + 1; j < bigramSets.Count; j++)
                similarities.Add(TextScoring.Jaccard(bigramSets[i], bigramSets[j]));
        }

        return similarities.Average();
    }

    private static double[] ReadWeights(IConfiguration configuration)
    {
        var section = configuration.GetSection("Genie:ConceptWeights");
        return new[]
        {
            section.GetValue("CourseMatch", DefaultCourseMatch),
            section.GetValue("RetrievalRelevance", DefaultRetrievalRelevance),
            section.GetValue("SourceCoverage", DefaultSourceCoverage),
            section.GetValue("SourceFreshness", DefaultSourceFreshness),
            section.GetValue("SourceAgreement", DefaultSourceAgreement)
        };
    }
}
