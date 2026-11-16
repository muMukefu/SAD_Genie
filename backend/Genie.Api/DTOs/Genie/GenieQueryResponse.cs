using Genie.Api.Enums;

namespace Genie.Api.DTOs.Genie;

/// <summary>
/// 结构化检索回答：事实全部来自数据库，附来源与最后确认时间。
/// </summary>
public record GenieQueryResponse(
    Guid LogId,
    GenieAnswerType AnswerType,
    GenieIntent Intent,
    string Answer,
    Guid? EventId,
    IReadOnlyList<GenieAnswerSource> Sources,
    bool HasUnverifiedSource,
    int ResponseTimeMs);

/// <summary>
/// 单个事实来源。Verified=false 表示该信息未经确认，界面与回答中需提示。
/// </summary>
public record GenieAnswerSource(
    string Label,
    string? SourceUrl,
    DateTimeOffset? LastVerifiedAt,
    bool Verified);
