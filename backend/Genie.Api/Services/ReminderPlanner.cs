using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface IReminderPlanner
{
    Task RebuildAsync(CampusEvent campusEvent, Guid userId, CancellationToken cancellationToken);
    Task CancelAsync(Guid eventId, Guid userId, CancellationToken cancellationToken);
}

public class ReminderPlanner : IReminderPlanner
{
    private readonly GenieDbContext _db;

    public ReminderPlanner(GenieDbContext db) => _db = db;

    public async Task RebuildAsync(CampusEvent campusEvent, Guid userId, CancellationToken cancellationToken)
    {
        var oldDeliveries = await _db.ReminderDeliveries
            .Where(delivery => delivery.EventId == campusEvent.Id
                && delivery.UserId == userId
                && (delivery.Status == ReminderDeliveryStatus.Pending
                    || delivery.Status == ReminderDeliveryStatus.Scheduled))
            .ToListAsync(cancellationToken);
        _db.ReminderDeliveries.RemoveRange(oldDeliveries);
        await _db.SaveChangesAsync(cancellationToken);

        if (campusEvent.Status is CampusEventStatus.Cancelled or CampusEventStatus.Completed)
        {
            return;
        }

        var anchor = campusEvent.DueTime ?? campusEvent.StartTime;
        if (anchor is null)
        {
            return;
        }

        var configuredRules = await _db.ReminderRules
            .Where(rule => rule.UserId == userId && rule.EventType == campusEvent.EventType && rule.Enabled)
            .ToListAsync(cancellationToken);

        var plans = configuredRules.Count > 0
            ? configuredRules.Select(rule => (
                OffsetMinutes: rule.OffsetMinutes,
                Channel: rule.Channel,
                RuleId: (Guid?)rule.Id))
            : DefaultOffsets(campusEvent.EventType)
                .Select(offset => (
                    OffsetMinutes: offset,
                    Channel: ReminderChannel.LocalNotification,
                    RuleId: (Guid?)null));

        foreach (var plan in plans)
        {
            var scheduledTime = anchor.Value.AddMinutes(-plan.OffsetMinutes);
            if (scheduledTime <= DateTimeOffset.UtcNow)
                continue;

            var alreadyExists = await _db.ReminderDeliveries.AnyAsync(delivery =>
                delivery.EventId == campusEvent.Id
                && delivery.UserId == userId
                && delivery.ScheduledTime == scheduledTime
                && delivery.Channel == plan.Channel
                && delivery.Status != ReminderDeliveryStatus.Cancelled,
                cancellationToken);

            if (!alreadyExists)
            {
                _db.ReminderDeliveries.Add(new ReminderDelivery
                {
                    EventId = campusEvent.Id,
                    UserId = userId,
                    ReminderRuleId = plan.RuleId,
                    Channel = plan.Channel,
                    ScheduledTime = scheduledTime
                });
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task CancelAsync(Guid eventId, Guid userId, CancellationToken cancellationToken)
    {
        var deliveries = await _db.ReminderDeliveries
            .Where(delivery => delivery.EventId == eventId
                && delivery.UserId == userId
                && (delivery.Status == ReminderDeliveryStatus.Pending
                    || delivery.Status == ReminderDeliveryStatus.Scheduled))
            .ToListAsync(cancellationToken);
        deliveries.ForEach(delivery => delivery.Status = ReminderDeliveryStatus.Cancelled);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static IReadOnlyList<int> DefaultOffsets(CampusEventType eventType) => eventType switch
    {
        CampusEventType.Assignment => new[] { 1440, 360 },
        CampusEventType.Exam => new[] { 10080, 1440, 120 },
        CampusEventType.Lecture => new[] { 1440, 60 },
        CampusEventType.ClassChange => new[] { 0 },
        CampusEventType.PersonalTask => new[] { 60 },
        _ => Array.Empty<int>()
    };
}
