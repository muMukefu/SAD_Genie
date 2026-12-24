using Genie.Api.Data;
using Genie.Api.DTOs.Community;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Search;
using Genie.Api.Services.Genie;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public sealed class CommunitySearchService(GenieDbContext db, GenieChatModelClient model, SearchSummaryCache summaries)
{
    internal IQueryable<Post> Candidates(SearchMatcher matcher, string? courseTag, PostZone? zone)
    {
        // 与 BoardService.FeedAsync 一致。公开帖上的课程标签不授予或限制板块访问权。
        var posts = db.Posts.AsNoTracking().Where(p => p.BoardId == null);
        if (zone.HasValue) posts = posts.Where(p => p.Zone == zone);
        if (!string.IsNullOrWhiteSpace(courseTag))
        {
            var tag = courseTag.ToLowerInvariant();
            posts = posts.Where(p => p.Tags.Any(t => t.CourseOffering.Name.ToLower() == tag ||
                (t.CourseOffering.Code != null && t.CourseOffering.Code.ToLower() == tag)));
        }

        if (matcher.CandidatePattern() is { } pattern)
            posts = posts.Where(p => Regex.IsMatch(p.Title.ToLower(), pattern) ||
                Regex.IsMatch(p.Content.ToLower(), pattern) ||
                p.Tags.Any(t => Regex.IsMatch(t.CourseOffering.Name.ToLower(), pattern) ||
                    (t.CourseOffering.Code != null && Regex.IsMatch(t.CourseOffering.Code.ToLower(), pattern))));

        return posts.OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id);
    }

    public async Task<CommunitySearchResponse> SearchAsync(
        Guid userId, string query, string? courseTag, PostZone? zone, int limit, CancellationToken ct)
    {
        var matcher = new SearchMatcher(query);
        var candidates = Candidates(matcher, courseTag, zone)
            .Select(p => new
            {
                p.Id, p.Title, p.Content, p.Author.Nickname, p.CreatedAt,
                Tags = p.Tags.OrderBy(t => t.CourseOffering.Name)
                    .Select(t => new { t.CourseOffering.Name, t.CourseOffering.Code }).ToList()
            });

        var exact = new List<CommunitySearchItem>();
        var similar = new List<CommunitySearchItem>();
        // 按时间依次读取，分别保留两组最新的结果，不能在分类之前 Take(limit)。
        await foreach (var post in candidates.AsAsyncEnumerable().WithCancellation(ct))
        {
            var labels = post.Tags.SelectMany(t => new[] { t.Name, t.Code ?? "" });
            if (matcher.Match(post.Title, post.Content, labels) is not { } match) continue;
            var bucket = match.Type == SearchMatchType.Exact ? exact : similar;
            if (bucket.Count == limit) continue;
            var names = post.Tags.Select(t => t.Name).Distinct().ToArray();
            bucket.Add(new(post.Id, post.Title, Excerpt(post.Content), post.Nickname,
                names.FirstOrDefault(), names, post.CreatedAt, match.Type, match.Similarity));
            if (exact.Count == limit) break;
        }

        var items = exact.Concat(similar).Take(limit).ToArray();
        if (items.Length < 2) return new(query, null, 0, items);

        var sources = items.Take(5).Select(p => new SearchSummarySource(p.Title, p.Excerpt)).ToArray();
        var summary = await model.SummarizeSearchAsync(userId, matcher.NormalizedQuery,
            items.Select(p => p.PostId).ToArray(), sources, summaries, ct);
        return new(query, summary, summary == null ? 0 : sources.Length, items);
    }

    private static string Excerpt(string body)
    {
        const int length = 120;
        if (body.Length <= length) return body;
        var end = char.IsHighSurrogate(body[length - 1]) ? length - 1 : length;
        return body[..end] + "…";
    }
}
