namespace Genie.Api.DTOs.Community;

public enum SearchMatchType { Exact, Similar }

public record CommunitySearchResponse(
    string Query,
    string? Summary,
    int SummaryPostCount,
    IReadOnlyList<CommunitySearchItem> Items);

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
