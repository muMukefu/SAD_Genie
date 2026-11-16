using Genie.Api.Data;
using Genie.Api.DTOs.Reminders;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface IReminderService
{
    Task<IReadOnlyList<ReminderDeliveryResponse>> GetPendingAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> MarkTriggeredAsync(Guid userId, Guid deliveryId, CancellationToken cancellationToken);
}

public class ReminderService : IReminderService
{
    private readonly GenieDbContext _db;

    public ReminderService(GenieDbContext db) => _db = db;

    public async Task<IReadOnlyList<ReminderDeliveryResponse>> GetPendingAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        var items = await _db.ReminderDeliveries
            .AsNoTracking()
            .Where(delivery => delivery.UserId == userId
                && (delivery.Status == ReminderDeliveryStatus.Pending
                    || delivery.Status == ReminderDeliveryStatus.Scheduled))
            .Select(delivery => new ReminderDeliveryResponse(
                delivery.Id,
                delivery.EventId,
                delivery.Event.Title,
                delivery.Event.EventType,
                delivery.Channel,
                delivery.ScheduledTime,
                delivery.Status))
            .ToListAsync(cancellationToken);

        return items
            .Where(item => item.ScheduledTime > DateTimeOffset.UtcNow)
            .OrderBy(item => item.ScheduledTime)
            .ToList();
    }

    public async Task<bool> MarkTriggeredAsync(Guid userId, Guid deliveryId, CancellationToken cancellationToken)
    {
        var delivery = await _db.ReminderDeliveries
            .SingleOrDefaultAsync(item => item.Id == deliveryId && item.UserId == userId, cancellationToken);
        if (delivery is null)
            return false;

        delivery.Status = ReminderDeliveryStatus.Triggered;
        delivery.ActualTime = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }
}
