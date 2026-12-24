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
/// 概念问答检索：从学习交流区 QnA 分区检索与问题相关的内容。
/// SQLite 阶段用 2-gram 关键词评分（标题命中权重 3、正文命中权重 1，长度归一 + 新鲜度衰减）；
/// 后续可替换为 PostgreSQL pgvector 向量实现。
/// </summary>
public interface IConceptRetriever
{
    Task<IReadOnlyList<RetrievedPost>> RetrieveAsync(Guid userId, string question,
        IReadOnlyList<Guid> courseIds, int topK, CancellationToken cancellationToken, Guid? excludedPostId = null);
}

public class KeywordConceptRetriever : IConceptRetriever
{
    private readonly GenieDbContext _db;

    public KeywordConceptRetriever(GenieDbContext db) => _db = db;

    public async Task<IReadOnlyList<RetrievedPost>> RetrieveAsync(Guid userId, string question,
        IReadOnlyList<Guid> courseIds, int topK, CancellationToken cancellationToken, Guid? excludedPostId = null)
    {
        var questionTerms = TextScoring.SearchTerms(question);
        if (questionTerms.Count == 0)
            return Array.Empty<RetrievedPost>();

        // 发布到全站的自动回复不能引用作者有权查看的受限旧帖。
        var publicOnly = excludedPostId.HasValue && await _db.Posts
            .AnyAsync(p => p.Id == excludedPostId && p.BoardId == null, cancellationToken);
        var enrolled = _db.Enrollments.Where(entry => entry.UserId == userId && entry.IsConfirmed && entry.Status == EnrollmentStatus.Active)
            .Select(entry => entry.CourseOfferingId);
        var posts = _db.Posts.AsNoTracking()
            .Where(post => post.Zone == PostZone.QnA
                && (excludedPostId == null || post.Id != excludedPostId)
                && (post.BoardId == null || (!publicOnly && enrolled.Contains(post.Board!.CourseOfferingId))));
        if (courseIds.Count > 0)
            posts = posts.Where(post => post.BoardId == null
                ? post.Tags.Any(t => courseIds.Contains(t.CourseOfferingId))
                : courseIds.Contains(post.Board!.CourseOfferingId));

        var candidates = await posts.Select(post => new
            {
                post.Id,
                post.Title,
                post.Content,
                post.CreatedAt,
                AuthorNickname = post.Author.Nickname,
                CourseName = post.Board!.CourseOffering.Name ?? post.Tags.OrderBy(t => t.CourseOfferingId)
                    .Select(t => t.CourseOffering.Name).FirstOrDefault() ?? "学习交流区"
            })
            .ToListAsync(cancellationToken);

        var now = DateTime.Now;
        return candidates
            .Select(post =>
            {
                var titleHits = TextScoring.SearchTerms(post.Title).Count(questionTerms.Contains);
                var contentHits = TextScoring.SearchTerms(post.Content).Count(questionTerms.Contains);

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
