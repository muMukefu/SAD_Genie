using Genie.Api.Models;
using Genie.Api.Services.Genie;
using Xunit;

namespace Genie.Api.Tests;

public class GenieAgentStatsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Stats_AggregatesOutcomesAndModelAttemptsWithinWindow()
    {
        await using var db = TestDb.Create();
        db.GenieAgentRuns.AddRange(
            Run(GenieAgentOutcome.Answered, 3, duration: 400),
            Run(GenieAgentOutcome.InsufficientEvidence, 1),
            Run(GenieAgentOutcome.GenerationTimedOut, 2, duration: 8000),
            Run(GenieAgentOutcome.Failed, null),
            Run(GenieAgentOutcome.Superseded, 3, duration: 200),
            Run(GenieAgentOutcome.Cancelled, null),
            Run(GenieAgentOutcome.Running, null),
            Run(GenieAgentOutcome.Answered, 3, ageHours: 25));
        await db.SaveChangesAsync();

        var config = GenieTestFactory.Configuration(new() { ["Genie:EstimatedCostPerModelAttemptCny"] = "0.02" });
        var stats = await new GenieAgentStatsService(db, new FixedClock(), config).GetAsync(1, CancellationToken.None);

        Assert.Equal(7, stats.StartedRuns);
        Assert.Equal(4, stats.MeasuredRuns);
        Assert.Equal(3, stats.RetrievalHits);
        Assert.Equal(0.75, stats.RetrievalCoverage);
        Assert.Equal(0.25, stats.AnswerSuccessRate);
        Assert.Equal(2, stats.GuidanceRuns);
        Assert.Equal(1, stats.GenerationTimedOutRuns);
        Assert.Equal(1, stats.FailedRuns);
        Assert.Equal(1, stats.SupersededRuns);
        Assert.Equal(1, stats.CancelledRuns);
        Assert.Equal(1, stats.RunningRuns);
        Assert.Equal(3, stats.ModelAttempts);
        Assert.Equal(8000, stats.ModelP95Ms);
        Assert.Equal(0.06m, stats.EstimatedModelCostCny);
    }

    [Fact]
    public async Task Stats_EmptyWindowDoesNotReportAnArtificialSuccessRate()
    {
        await using var db = TestDb.Create();
        var stats = await new GenieAgentStatsService(db, new FixedClock(), GenieTestFactory.Configuration())
            .GetAsync(30, CancellationToken.None);

        Assert.Equal(0, stats.StartedRuns);
        Assert.Null(stats.AnswerSuccessRate);
        Assert.Null(stats.RetrievalCoverage);
        Assert.Null(stats.ModelP95Ms);
        Assert.Equal(0m, stats.EstimatedModelCostCny);
    }

    private static GenieAgentRun Run(GenieAgentOutcome outcome, int? evidence, int? duration = null, int ageHours = 1)
        => new()
        {
            StartedAtUtc = Now.UtcDateTime.AddHours(-ageHours),
            EvidenceCount = evidence,
            Outcome = outcome,
            ModelAttempted = duration.HasValue,
            GenerationTimeMs = duration
        };

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
