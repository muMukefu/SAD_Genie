using Genie.Api.Data;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public record RetrievedPost(
    Guid PostId,
    string CourseName,
    string Title,
    string Content,
    string AuthorNickname,
    DateTime CreatedAt,
    double RelevanceScore);

/// <summary>
/// 概念问答检索：从课程板块 QnA 分区检索与问题相关的内容。
/// SQLite 阶段用 2-gram 关键词评分（标题命中权重 3、正文命中权重 1，长度归一 + 新鲜度衰减）；
/// 后续可替换为 PostgreSQL pgvector 向量实现。
/// </summary>
public interface IConceptRetriever
{
    Task<IReadOnlyList<RetrievedPost>> RetrieveAsync(Guid userId, string question,
        IReadOnlyList<Guid> courseIds, int topK, CancellationToken cancellationToken);
}

public class KeywordConceptRetriever : IConceptRetriever
{
    private readonly GenieDbContext _db;

    public KeywordConceptRetriever(GenieDbContext db) => _db = db;

    public async Task<IReadOnlyList<RetrievedPost>> RetrieveAsync(Guid userId, string question,
        IReadOnlyList<Guid> courseIds, int topK, CancellationToken cancellationToken)
    {
        var questionBigrams = TextScoring.Bigrams(question);
        if (questionBigrams.Count == 0)
            return Array.Empty<RetrievedPost>();

        // 未指定课程时检索用户全部已加入课程的板块
        var targetCourseIds = courseIds.Count > 0
            ? courseIds.ToList()
            : await _db.Enrollments
                .Where(enrollment => enrollment.UserId == userId && enrollment.Status == EnrollmentStatus.Active)
                .Select(enrollment => enrollment.CourseOfferingId)
                .ToListAsync(cancellationToken);

        if (targetCourseIds.Count == 0)
            return Array.Empty<RetrievedPost>();

        var candidates = await _db.Posts.AsNoTracking()
            .Where(post => post.Zone == PostZone.QnA
                && targetCourseIds.Contains(post.Board.CourseOfferingId))
            .Select(post => new
            {
                post.Id,
                post.Title,
                post.Content,
                post.CreatedAt,
                AuthorNickname = post.Author.Nickname,
                CourseName = post.Board.CourseOffering.Name
            })
            .ToListAsync(cancellationToken);

        var now = DateTime.Now;
        return candidates
            .Select(post =>
            {
                var titleHits = TextScoring.Bigrams(post.Title).Count(questionBigrams.Contains);
                var contentHits = TextScoring.Bigrams(post.Content).Count(questionBigrams.Contains);

                // 噪声过滤：标题未命中且正文仅 1 个 2-gram 命中视为偶然（如"传递依赖"中的"依赖"），不纳入检索。
                if (titleHits == 0 && contentHits < 2)
                    return null;

                var raw = titleHits * 3 + contentHits;
                var normalized = raw / (1 + Math.Log2(1 + post.Content.Length));
                var relevance = Math.Min(1.0, normalized);
                var final = relevance * TextScoring.Freshness(post.CreatedAt, now);
                return new RetrievedPost(post.Id, post.CourseName, post.Title, post.Content,
                    post.AuthorNickname, post.CreatedAt, Math.Round(final, 4));
            })
            .Where(post => post is not null)
            .Select(post => post!)
            .OrderByDescending(post => post.RelevanceScore)
            .Take(topK)
            .ToList();
    }
}
