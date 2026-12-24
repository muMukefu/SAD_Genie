using System.ComponentModel.DataAnnotations;
using Genie.Api.Enums;
using System.Text.Json.Serialization;

namespace Genie.Api.DTOs.Boards;

public record PostResponse(
    Guid Id,
    Guid? BoardId,
    string Title,
    string Content,
    PostZone Zone,
    int? TeachingWeek,
    int ReplyCount,
    string AuthorNickname,
    DateTime CreatedAt,
    int LikeCount = 0,
    bool LikedByMe = false,
    Guid AuthorId = default,
    bool FavoritedByMe = false,
    int FavoriteCount = 0,
    IReadOnlyList<CourseTagResponse>? Tags = null)
{
    public bool? AiReplyEnabled { get; init; }
    public int? AiReplyDelayMinutes { get; init; }
    public DateTime? AiReplyDueAt { get; init; }
    public AiReplyState AiReplyState { get; init; }
    public string? AiReplySkipReason { get; init; }
    public bool IsPinned { get; init; }
    public bool IsFeatured { get; init; }
}

public record CourseTagResponse(Guid Id, string Name, string Code);

public record PostsPageResponse(
    IReadOnlyList<PostResponse> Items,
    int Total,
    int Page,
    int PageSize);

public record PostDetailResponse(
    PostResponse Post,
    IReadOnlyList<CommentResponse> Comments);

/// <summary>我加入的课程板块（GET /api/boards）。</summary>
public record BoardSummaryResponse(
    Guid Id,
    string Name,
    Guid CourseOfferingId,
    string CourseName);

/// <summary>点赞 toggle 的返回：当前是否已赞 + 最新点赞数。</summary>
public record LikeResponse(bool Liked, int LikeCount);

public record CommentResponse(
    Guid Id,
    string? AuthorNickname,
    bool IsAIAnswer,
    double? Confidence,
    ReviewStatus ReviewStatus,
    string Content,
    DateTime CreatedAt,
    bool IsGenieGuidance = false,
    IReadOnlyList<GeniePostCitation>? AISources = null,
    Guid? AuthorId = null,
    bool FeedbackSubmitted = false,
    AuthorType AuthorType = AuthorType.Human,
    string? AiModelName = null,
    Guid? ParentCommentId = null,
    Guid? ReplyToCommentId = null,
    string? ReplyToNickname = null,
    bool IsDeleted = false);

public record GeniePostCitation(Guid PostId, string Title, string SourceUrl);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class CreatePostRequest
{
    public bool? AiReplyEnabled { get; set; }
    [Range(0, 120), JsonNumberHandling(JsonNumberHandling.Strict)]
    public int? AiReplyDelayMinutes { get; set; }

    [Required, MaxLength(3)]
    public Guid[] CourseIds { get; set; } = [];

    [Required, MaxLength(100)]
    public string Title { get; set; } = string.Empty;

    [Required, MaxLength(2000)]
    public string Content { get; set; } = string.Empty;

    public PostZone Zone { get; set; } = PostZone.Casual;

    [Range(1, 30)]
    public int? TeachingWeek { get; set; }
}

public class CreateCommentRequest
{
    [Required, MaxLength(2000)]
    public string Content { get; set; } = string.Empty;

    /// <summary>回复的父评论；为空表示根评论。回复楼中楼时由后端归一到根评论下。</summary>
    public Guid? ParentCommentId { get; set; }
}

public record FavoriteResponse(bool Favorited, int FavoriteCount);
