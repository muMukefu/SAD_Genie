namespace Genie.Api.DTOs.Community;

public enum SearchMatchType { Exact, Similar }

public record CommunitySearchResponse(
    string Query,
    string? Summary,
    int SummaryPostCount,
    IReadOnlyList<CommunitySearchItem> Items);

/// <summary>
/// 单条搜索结果。BoardName 为兼容既有契约字段名而保留：公开帖没有所属板块，
/// 实际取首个课程标签名，无课程标签时为 null。
/// </summary>
public record CommunitySearchItem(
    Guid PostId,
    string Title,
    string Excerpt,
    string AuthorNickname,
    string? BoardName,
    string[] CourseTags,
    DateTime CreatedAt,
    SearchMatchType MatchType,
    double? Similarity)
{
    public string Url => $"/posts/{PostId}";
}
