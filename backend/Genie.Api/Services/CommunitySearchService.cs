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

        // SQL 初筛比内存匹配更宽松：任一字段命中片段、分词或整段字面量，
        // 或含可折叠字符即可，见 SearchMatcher.CandidatePattern。
        var pattern = matcher.CandidatePattern();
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
        // 纯空白或纯标点没有可检索内容，按接口文档直接返回空结果，不扫描任何帖子。
        if (!matcher.HasSearchableContent) return new(query, null, 0, Array.Empty<CommunitySearchItem>());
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
            var labels = post.Tags.SelectMany(t => new[] { t.Name, t.Code }).OfType<string>();
            SearchMatch? match;
            // 已经够填满返回条数后，后续相似项反正会被 Take(limit) 截掉，
            // 因此只需继续判断完全匹配：跳过同义词替换与 2-gram 计算，但仍遍历全部候选，
            // 保证排在相似项之后的完全匹配不会被漏掉。
            if (exact.Count + similar.Count >= limit)
                match = matcher.IsExact(post.Title, post.Content, labels)
                    ? new SearchMatch(SearchMatchType.Exact, null) : null;
            else
                match = matcher.Match(post.Title, post.Content, labels);
            if (match is not { } found) continue;
            var bucket = found.Type == SearchMatchType.Exact ? exact : similar;
            if (bucket.Count == limit) continue;
            var names = post.Tags.Select(t => t.Name).Distinct().ToArray();
            bucket.Add(new(post.Id, post.Title, Excerpt(post.Content), post.Nickname,
                names.FirstOrDefault(), names, post.CreatedAt, found.Type, found.Similarity));
            if (exact.Count == limit) break;
        }

        var items = exact.Concat(similar).Take(limit).ToArray();
        if (items.Length < 2) return new(query, null, 0, items);

        var sources = items.Take(5).Select(p => new SearchSummarySource(p.Title, p.Excerpt)).ToArray();
        var summary = await model.SummarizeSearchAsync(userId, matcher.NormalizedQuery,
            items.Select(p => p.PostId).ToArray(), sources, summaries, ct);
        return new(query, summary, summary == null ? 0 : sources.Length, items);
    }

    // 按 Unicode 码点截断，避免把 emoji 等代理对切成半个字符。
    // 只扫描到截断点，不对整段正文做 ToArray。
    private static string Excerpt(string body)
    {
        const int length = 120;
        var chars = 0;
        for (var runes = 0; runes < length && chars < body.Length; runes++)
            chars += char.IsHighSurrogate(body[chars]) && chars + 1 < body.Length ? 2 : 1;
        return chars >= body.Length ? body : string.Concat(body.AsSpan(0, chars), "…");
    }
}
