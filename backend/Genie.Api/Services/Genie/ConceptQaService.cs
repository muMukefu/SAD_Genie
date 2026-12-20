using Genie.Api.DTOs.Genie;

namespace Genie.Api.Services.Genie;

public record GenieConceptResult(
    string Answer,
    IReadOnlyList<GenieAnswerSource> Sources,
    bool WasAnswered,
    double Confidence,
    bool UsedModel);

/// <summary>
/// Genie 通道二：概念性问答（RAG）。
/// 流程：匹配课程 → 检索板块 QnA 内容 → 加权置信度 → 达阈值生成带引用回答，否则拒答并推荐提问对象。
/// 置信度阈值与权重来自配置（Genie:ConceptThreshold / Genie:ConceptWeights），随评测校准，不硬编码。
/// </summary>
public interface IConceptQaService
{
    Task<GenieConceptResult> AnswerAsync(Guid userId, string question, CancellationToken cancellationToken);
}

public class ConceptQaService : IConceptQaService
{
    private const double DefaultThreshold = 0.7;
    private const int DefaultTopK = 5;

    private readonly ICourseMatcher _courseMatcher;
    private readonly IConceptRetriever _retriever;
    private readonly IConfidenceCalculator _confidenceCalculator;
    private readonly IAnswerGenerator _answerGenerator;
    private readonly double _threshold;
    private readonly int _topK;
    private readonly DeepSeekQueryClient? _deepSeek;

    public ConceptQaService(ICourseMatcher courseMatcher, IConceptRetriever retriever,
        IConfidenceCalculator confidenceCalculator, IAnswerGenerator answerGenerator, IConfiguration configuration,
        DeepSeekQueryClient? deepSeek = null)
    {
        _courseMatcher = courseMatcher;
        _retriever = retriever;
        _confidenceCalculator = confidenceCalculator;
        _answerGenerator = answerGenerator;
        _deepSeek = deepSeek;
        _threshold = configuration.GetValue("Genie:ConceptThreshold", DefaultThreshold);
        _topK = configuration.GetValue("Genie:RetrievalTopK", DefaultTopK);
    }

    public async Task<GenieConceptResult> AnswerAsync(Guid userId, string question,
        CancellationToken cancellationToken)
    {
        var courses = await _courseMatcher.MatchAsync(userId, question, cancellationToken);
        var courseIds = courses.Select(course => course.Id).ToList();

        var posts = await _retriever.RetrieveAsync(userId, question, courseIds, _topK, cancellationToken);
        var breakdown = _confidenceCalculator.Calculate(question, posts, courses.Count > 0);

        if (!double.IsFinite(breakdown.Total) || breakdown.Total < _threshold)
        {
            var courseHint = courses.Count == 0 ? "校园论坛"
                : "校园论坛选择" + string.Join("、", courses.Select(course => $"《{course.Name}》")) + "标签并";
            var answer = $"抱歉，我还没有找到足够的课程资料来可靠地回答这个问题（置信度 {breakdown.Total:P0}）。\n"
                + $"建议：\n· 在{courseHint}发帖提问，同学或助教会回复你；\n· 或直接向老师/助教确认。";
            return new GenieConceptResult(answer, Array.Empty<GenieAnswerSource>(), false, breakdown.Total, false);
        }

        var generated = _deepSeek != null && breakdown.Total >= DefaultThreshold
            ? await _deepSeek.AnswerAsync(userId, question, posts, cancellationToken) : null;
        generated ??= await _answerGenerator.GenerateAsync(question, posts, cancellationToken);
        var sources = posts.Where(post => generated.CitedPostIds?.Contains(post.PostId) ?? true)
            .Select(post => new GenieAnswerSource(
                $"校园论坛 · {post.CourseName} · {post.Title}", $"/api/posts/{post.PostId}", null, false)).ToList();
        var answerText = generated.Answer
            + $"\n\n（置信度 {breakdown.Total:P0}，依据校园论坛 {sources.Count} 条讨论）";
        return new GenieConceptResult(answerText, sources, true, breakdown.Total, generated.UsedModel);
    }
}
