namespace Genie.Api.Models;

public enum GenieAgentOutcome
{
    Running,
    Answered,
    InsufficientEvidence,
    GenerationTimedOut,
    GenerationUnavailable,
    EmptyAnswer,
    Superseded,
    Failed,
    Cancelled
}

/// <summary>后台 Agent 单次执行记录，只保存统计所需的数据。</summary>
public sealed class GenieAgentRun
{
    public Guid Id { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public GenieAgentOutcome Outcome { get; set; }
    public int? EvidenceCount { get; set; }
    public bool ModelAttempted { get; set; }
    public int? GenerationTimeMs { get; set; }
}
