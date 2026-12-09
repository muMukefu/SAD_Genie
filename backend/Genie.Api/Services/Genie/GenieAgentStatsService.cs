using Genie.Api.Data;
using Genie.Api.DTOs.Genie;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public sealed class GenieAgentStatsService(GenieDbContext db, TimeProvider clock, IConfiguration configuration)
{
    public async Task<GenieAgentStatsResponse> GetAsync(int days, CancellationToken cancellationToken)
    {
        var to = clock.GetUtcNow().UtcDateTime;
        var from = to.AddDays(-days);
        var runs = await db.GenieAgentRuns
            .Where(run => run.StartedAtUtc >= from && run.StartedAtUtc < to)
            .Select(run => new { run.Outcome, run.EvidenceCount, run.ModelAttempted, run.GenerationTimeMs })
            .ToListAsync(cancellationToken);

        var counts = runs.GroupBy(run => run.Outcome).ToDictionary(group => group.Key, group => group.Count());
        var answered = counts.GetValueOrDefault(GenieAgentOutcome.Answered);
        var insufficient = counts.GetValueOrDefault(GenieAgentOutcome.InsufficientEvidence);
        var timedOut = counts.GetValueOrDefault(GenieAgentOutcome.GenerationTimedOut);
        var unavailable = counts.GetValueOrDefault(GenieAgentOutcome.GenerationUnavailable);
        var empty = counts.GetValueOrDefault(GenieAgentOutcome.EmptyAnswer);
        var failed = counts.GetValueOrDefault(GenieAgentOutcome.Failed);
        var guidance = insufficient + timedOut + unavailable + empty;
        var measured = answered + guidance + failed;
        var retrievalHits = runs.Count(run => run.EvidenceCount > 0 && run.Outcome is not
            (GenieAgentOutcome.Superseded or GenieAgentOutcome.Cancelled or GenieAgentOutcome.Running));

        var modelAttempts = runs.Where(run => run.ModelAttempted).ToArray();
        var durations = modelAttempts.Where(run => run.GenerationTimeMs.HasValue)
            .Select(run => run.GenerationTimeMs!.Value)
            .Order()
            .ToArray();
        var price = configuration.GetValue<decimal?>("Genie:EstimatedCostPerModelAttemptCny");
        decimal? estimatedCost = modelAttempts.Length == 0 ? 0m
            : price is >= 0m ? modelAttempts.Length * price : null;

        return new GenieAgentStatsResponse(from, to, runs.Count, counts.GetValueOrDefault(GenieAgentOutcome.Running),
            measured, retrievalHits, Ratio(retrievalHits, measured), answered, Ratio(answered, measured),
            guidance, insufficient, timedOut, unavailable, empty, failed,
            counts.GetValueOrDefault(GenieAgentOutcome.Superseded), counts.GetValueOrDefault(GenieAgentOutcome.Cancelled),
            modelAttempts.Length, durations.Length == 0 ? null : durations[(int)Math.Ceiling(durations.Length * 0.95) - 1],
            estimatedCost);
    }

    private static double? Ratio(int numerator, int denominator) =>
        denominator == 0 ? null : (double)numerator / denominator;
}
