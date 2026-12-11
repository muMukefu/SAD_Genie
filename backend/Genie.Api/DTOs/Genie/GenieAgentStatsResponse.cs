namespace Genie.Api.DTOs.Genie;

public sealed record GenieAgentStatsResponse(
    DateTime FromUtc,
    DateTime ToUtc,
    int StartedRuns,
    int RunningRuns,
    int MeasuredRuns,
    int RetrievalHits,
    double? RetrievalCoverage,
    int AnsweredRuns,
    double? AnswerSuccessRate,
    int GuidanceRuns,
    int InsufficientEvidenceRuns,
    int GenerationTimedOutRuns,
    int GenerationUnavailableRuns,
    int EmptyAnswerRuns,
    int FailedRuns,
    int SupersededRuns,
    int CancelledRuns,
    int ModelAttempts,
    int? ModelP95Ms,
    decimal? EstimatedModelCostCny);
