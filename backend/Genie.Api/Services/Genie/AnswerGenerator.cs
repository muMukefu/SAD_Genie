namespace Genie.Api.Services.Genie;

public record GeneratedAnswer(string Answer, bool UsedModel, IReadOnlyList<Guid>? CitedPostIds = null);

public interface IAnswerGenerator
{
    /// <summary>外部模型适配器设为 true，使超时和失败的调用也纳入监控。</summary>
    bool UsesExternalModel => false;

    /// <summary>
    /// 基于检索到的学习交流区内容生成带引用的建议性回答。
    /// 当前为抽取式兜底（L1 规则，不调用大模型）；接入 API Key 后可用
    /// LLM 实现替换（L2），生成后仍需保留引用。
    /// </summary>
    Task<GeneratedAnswer> GenerateAsync(string question, IReadOnlyList<RetrievedPost> context,
        CancellationToken cancellationToken);
}

public class ExtractiveAnswerGenerator : IAnswerGenerator
{
    private const int MaxCitedPosts = 3;

    public Task<GeneratedAnswer> GenerateAsync(string question, IReadOnlyList<RetrievedPost> context,
        CancellationToken cancellationToken)
    {
        var questionBigrams = TextScoring.Bigrams(question);
        var cited = context.Take(MaxCitedPosts).ToList();

        var lines = new List<string>();
        for (var i = 0; i < cited.Count; i++)
        {
            var post = cited[i];
            var sentences = TextScoring.Sentences(post.Content);
            if (sentences.Count == 0)
                continue;

            // 选取与问题最相关的一句话；无命中时取第一句
            var best = sentences
                .Select(sentence => (Sentence: sentence,
                    Score: TextScoring.Bigrams(sentence).Count(questionBigrams.Contains)))
                .OrderByDescending(item => item.Score)
                .First();
            var sentence = best.Score > 0 ? best.Sentence : sentences[0];

            lines.Add($"{i + 1}. 《{post.CourseName}》【{post.Title}】（{post.AuthorNickname}，{post.CreatedAt:M月d日}）\n   \"{sentence}\"");
        }

        if (lines.Count == 0)
        {
            return Task.FromResult(new GeneratedAnswer("未找到可引用的学习交流区内容。", false));
        }

        var answer = "根据学习交流区的相关讨论，给你以下参考：\n\n"
            + string.Join("\n\n", lines)
            + "\n\n以上内容来自同学分享，属于建议性回答，请结合教材与老师讲解使用。";

        return Task.FromResult(new GeneratedAnswer(answer, false));
    }
}
