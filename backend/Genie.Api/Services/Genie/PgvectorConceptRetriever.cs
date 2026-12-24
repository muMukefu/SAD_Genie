using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Genie.Api.Data;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Genie.Api.Services.Genie;

internal sealed class PgvectorConceptRetriever(
    GenieDbContext db,
    PgvectorEmbeddingStore store,
    IGenieEmbeddingClient embeddings,
    KeywordConceptRetriever fallback,
    IConfiguration configuration,
    ILogger<PgvectorConceptRetriever> logger) : IConceptRetriever
{
    public async Task<IReadOnlyList<RetrievedPost>> RetrieveAsync(Guid userId, string question,
        IReadOnlyList<Guid> courseIds, int topK, CancellationToken cancellationToken, Guid? excludedPostId = null)
    {
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(8));
            return await RetrieveVectorsAsync(userId, question, courseIds, topK, excludedPostId, deadline.Token);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is NpgsqlException or HttpRequestException or OperationCanceledException or TimeoutException)
        {
            logger.LogWarning("Genie 向量检索暂不可用，使用关键词检索。ErrorType: {ErrorType}", exception.GetType().Name);
            return await fallback.RetrieveAsync(userId, question, courseIds, topK, cancellationToken, excludedPostId);
        }
    }

    private async Task<IReadOnlyList<RetrievedPost>> RetrieveVectorsAsync(Guid userId, string question,
        IReadOnlyList<Guid> courseIds, int topK, Guid? excludedPostId, CancellationToken cancellationToken)
    {
        if (topK <= 0 || string.IsNullOrWhiteSpace(question))
            return [];

        // 发布到全站的自动回复不能引用作者有权查看的受限旧帖。
        var publicOnly = excludedPostId.HasValue && await db.Posts
            .AnyAsync(p => p.Id == excludedPostId && p.BoardId == null, cancellationToken);
        var enrolled = db.Enrollments.Where(entry => entry.UserId == userId && entry.IsConfirmed && entry.Status == EnrollmentStatus.Active)
            .Select(entry => entry.CourseOfferingId);
        var posts = db.Posts.AsNoTracking().Where(post => post.Zone == PostZone.QnA
            && (excludedPostId == null || post.Id != excludedPostId)
            && (post.BoardId == null || (!publicOnly && enrolled.Contains(post.Board!.CourseOfferingId))));
        if (courseIds.Count > 0)
            posts = posts.Where(post => post.BoardId == null
                ? post.Tags.Any(t => courseIds.Contains(t.CourseOfferingId))
                : courseIds.Contains(post.Board!.CourseOfferingId));

        var candidates = await posts.OrderByDescending(post => post.CreatedAt).ThenBy(post => post.Id)
            .Take(500).Select(post => new RetrievedPost(post.Id, post.Board!.CourseOffering.Name ?? post.Tags.OrderBy(t => t.CourseOfferingId)
                    .Select(t => t.CourseOffering.Name).FirstOrDefault() ?? "学习交流区",
                post.Title, post.Content, post.Author.Nickname, post.CreatedAt, 0))
            .ToListAsync(cancellationToken);
        if (candidates.Count == 0)
            return [];

        var inputs = candidates.Select(candidate =>
        {
            var body = $"{candidate.Title}\n{candidate.Content}".Trim();
            return (candidate.PostId, Body: body, Hash: Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))));
        }).ToArray();
        var existing = await store.GetHashesAsync(inputs.Select(item => item.PostId).ToArray(), cancellationToken);
        var missing = inputs.Where(item => existing.GetValueOrDefault(item.PostId) != item.Hash).Take(32).ToArray();

        var vectors = await embeddings.EmbedAsync([question, .. missing.Select(item => item.Body)], cancellationToken);
        if (missing.Length > 0)
        {
            await store.UpsertAsync(missing.Select((item, index) =>
                (item.PostId, item.Hash, Vector: vectors[index + 1])).ToList(), cancellationToken);
            foreach (var item in missing)
                existing[item.PostId] = item.Hash;
        }

        var indexed = inputs.Where(item => existing.GetValueOrDefault(item.PostId) == item.Hash).ToArray();
        if (indexed.Length == 0)
            return [];
        var minSimilarity = configuration.GetValue("Genie:Vector:MinimumSimilarity", 0.55);
        minSimilarity = double.IsFinite(minSimilarity) ? Math.Clamp(minSimilarity, 0, 1) : 0.55;
        var ranked = await store.SearchAsync(indexed.Select(item => item.PostId).ToArray(),
            indexed.Select(item => item.Hash).ToArray(), vectors[0], minSimilarity, topK, cancellationToken);
        var byId = candidates.ToDictionary(candidate => candidate.PostId);
        return ranked.Select(result => byId[result.PostId] with { RelevanceScore = result.Similarity }).ToArray();
    }
}

internal sealed class PgvectorEmbeddingStore(NpgsqlDataSource dataSource, GenieModelOptions options)
{
    private readonly string _modelKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        $"{options.BaseUrl.TrimEnd('/')}\n{options.EmbeddingDeployment}")));

    public async Task<Dictionary<Guid, string>> GetHashesAsync(Guid[] postIds, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT post_id, content_hash FROM genie_post_embeddings WHERE model_key = $1 AND post_id = ANY($2)
            """);
        command.Parameters.AddWithValue(_modelKey);
        command.Parameters.AddWithValue(postIds);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new Dictionary<Guid, string>();
        while (await reader.ReadAsync(cancellationToken))
            result.Add(reader.GetGuid(0), reader.GetString(1));
        return result;
    }

    public async Task UpsertAsync(IReadOnlyList<(Guid PostId, string Hash, float[] Vector)> items,
        CancellationToken cancellationToken)
    {
        await using var batch = dataSource.CreateBatch();
        foreach (var item in items)
        {
            var command = new NpgsqlBatchCommand("""
                INSERT INTO genie_post_embeddings (post_id, model_key, content_hash, embedding)
                VALUES ($1, $2, $3, CAST($4 AS vector))
                ON CONFLICT (post_id, model_key) DO UPDATE SET
                    content_hash = EXCLUDED.content_hash, embedding = EXCLUDED.embedding
                """);
            command.Parameters.AddWithValue(item.PostId);
            command.Parameters.AddWithValue(_modelKey);
            command.Parameters.AddWithValue(item.Hash);
            command.Parameters.AddWithValue(FormatVector(item.Vector));
            batch.BatchCommands.Add(command);
        }
        await batch.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<(Guid PostId, double Similarity)>> SearchAsync(Guid[] postIds, string[] hashes,
        float[] query, double minimumSimilarity, int topK, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT stored.post_id, 1 - (stored.embedding <=> CAST($4 AS vector)) AS similarity
            FROM genie_post_embeddings stored
            JOIN unnest($2::uuid[], $3::text[]) AS allowed(post_id, content_hash)
                ON stored.post_id = allowed.post_id AND stored.content_hash = allowed.content_hash
            WHERE stored.model_key = $1 AND vector_dims(stored.embedding) = vector_dims(CAST($4 AS vector))
            ORDER BY similarity DESC, stored.post_id
            LIMIT $5
            """);
        command.Parameters.AddWithValue(_modelKey);
        command.Parameters.AddWithValue(postIds);
        command.Parameters.AddWithValue(hashes);
        command.Parameters.AddWithValue(FormatVector(query));
        command.Parameters.AddWithValue(topK);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var result = new List<(Guid, double)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var similarity = reader.GetDouble(1);
            if (double.IsFinite(similarity) && similarity >= minimumSimilarity)
                result.Add((reader.GetGuid(0), Math.Clamp(similarity, 0, 1)));
        }
        return result;
    }

    private static string FormatVector(float[] vector) =>
        $"[{string.Join(',', vector.Select(value => value.ToString("R", CultureInfo.InvariantCulture)))}]";
}
