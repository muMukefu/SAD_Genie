using Genie.Api.Enums;

namespace Genie.Api.DTOs.Admin;

/// <summary>
/// 复核队列中的单条 AI 回答（C11 / C8）。
/// </summary>
public class ReviewQueueItemResponse
{
    public AuthorType AuthorType { get; set; }
    public string? AiModelName { get; set; }
    public Guid CommentId { get; set; }
    public string Content { get; set; } = string.Empty;
    public double? Confidence { get; set; }
    public int NegativeCount { get; set; }
    public ReviewStatus ReviewStatus { get; set; }
    public bool IsHidden { get; set; }
    public DateTime AnswerCreatedAt { get; set; }
    public DateTimeOffset? FirstFeedbackAt { get; set; }
    public Guid PostId { get; set; }
    public string PostTitle { get; set; } = string.Empty;
    public Guid BoardId { get; set; }
    public string CourseName { get; set; } = string.Empty;
}

/// <summary>
/// 复核队列分页结果。
/// </summary>
public class ReviewQueuePageResponse
{
    public List<ReviewQueueItemResponse> Items { get; set; } = new();
    public int Total { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}
