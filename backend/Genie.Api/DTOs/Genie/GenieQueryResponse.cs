using Genie.Api.Enums;

namespace Genie.Api.DTOs.Genie;

/// <summary>
/// Genie 回答：结构化检索的事实全部来自数据库，概念问答附引用与置信度。
/// </summary>
public record GenieQueryResponse(
    Guid LogId,
    GenieAnswerType AnswerType,
    GenieIntent Intent,
    string Answer,
    Guid? EventId,
    IReadOnlyList<GenieAnswerSource> Sources,
    bool HasUnverifiedSource,
    double? Confidence,
    int ResponseTimeMs);

/// <summary>
/// 单个事实来源。Verified=false 表示该信息未经确认，界面与回答中需提示。
/// </summary>
public record GenieAnswerSource(
    string Label,
    string? SourceUrl,
    DateTimeOffset? LastVerifiedAt,
    bool Verified);
