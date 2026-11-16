using Genie.Api.Data;
using Genie.Api.DTOs.Reminders;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface IReminderService
{
    Task<IReadOnlyList<ReminderDeliveryResponse>> GetPendingAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> MarkTriggeredAsync(Guid userId, Guid deliveryId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReminderRuleResponse>> GetRulesAsync(Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReminderRuleResponse>> ReplaceRulesAsync(Guid userId, UpsertReminderRulesRequest request, CancellationToken cancellationToken);
    Task<bool> SnoozeAsync(Guid userId, Guid deliveryId, int snoozeMinutes, CancellationToken cancellationToken);
    Task<IReadOnlyList<ReminderDeliveryResponse>> GetLogsAsync(Guid userId, Guid? eventId, int limit, CancellationToken cancellationToken);
}

public class ReminderService : IReminderService
{
    private readonly GenieDbContext _db;
    private readonly IReminderPlanner _reminderPlanner;

    public ReminderService(GenieDbContext db, IReminderPlanner reminderPlanner)
    {
        _db = db;
        _reminderPlanner = reminderPlanner;
    }

    /// <summary>
    /// 客户端同步用：返回全部待处理投递记录（含已到点/逾期的），
    /// 由客户端注册本地通知，已到点的立即触发并回传 triggered。
    /// </summary>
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

        // SQLite 不支持 DateTimeOffset 排序，MVP 数据量小，内存排序。
        return items.OrderBy(item => item.ScheduledTime).ToList();
    }

    public async Task<bool> MarkTriggeredAsync(Guid userId, Guid deliveryId, CancellationToken cancellationToken)
    {
        var delivery = await _db.ReminderDeliveries
            .SingleOrDefaultAsync(item => item.Id == deliveryId && item.UserId == userId, cancellationToken);
        if (delivery is null || delivery.Status is not (ReminderDeliveryStatus.Pending or ReminderDeliveryStatus.Scheduled))
            return false;

        delivery.Status = ReminderDeliveryStatus.Triggered;
        delivery.ActualTime = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<ReminderRuleResponse>> GetRulesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var rules = await _db.ReminderRules
            .AsNoTracking()
            .Where(rule => rule.UserId == userId)
            .OrderBy(rule => rule.EventType)
            .ThenBy(rule => rule.OffsetMinutes)
            .ToListAsync(cancellationToken);

        return rules.Select(rule => new ReminderRuleResponse(
            rule.Id, rule.EventType, rule.OffsetMinutes, rule.Channel, rule.Enabled, rule.RespectQuietHours)).ToList();
    }

    /// <summary>
    /// 整体替换某事件类型的提醒规则，并重建该用户受影响事件的提醒计划。
    /// </summary>
    public async Task<IReadOnlyList<ReminderRuleResponse>> ReplaceRulesAsync(Guid userId,
        UpsertReminderRulesRequest request, CancellationToken cancellationToken)
    {
        var existing = await _db.ReminderRules
            .Where(rule => rule.UserId == userId && rule.EventType == request.EventType)
            .ToListAsync(cancellationToken);
        _db.ReminderRules.RemoveRange(existing);

        var newRules = request.Rules
            .DistinctBy(rule => (rule.OffsetMinutes, rule.Channel))
            .Select(rule => new ReminderRule
            {
                UserId = userId,
                EventType = request.EventType,
                OffsetMinutes = rule.OffsetMinutes,
                Channel = rule.Channel
            })
            .ToList();
        _db.ReminderRules.AddRange(newRules);
        await _db.SaveChangesAsync(cancellationToken);

        await RebuildAffectedEventsAsync(userId, request.EventType, cancellationToken);

        return newRules.Select(rule => new ReminderRuleResponse(
            rule.Id, rule.EventType, rule.OffsetMinutes, rule.Channel, rule.Enabled, rule.RespectQuietHours)).ToList();
    }

    public async Task<bool> SnoozeAsync(Guid userId, Guid deliveryId, int snoozeMinutes, CancellationToken cancellationToken)
    {
        var delivery = await _db.ReminderDeliveries
            .SingleOrDefaultAsync(item => item.Id == deliveryId && item.UserId == userId, cancellationToken);
        if (delivery is null || delivery.Status is not (ReminderDeliveryStatus.Pending or ReminderDeliveryStatus.Scheduled))
            return false;

        delivery.ScheduledTime = DateTimeOffset.UtcNow.AddMinutes(snoozeMinutes);
        delivery.Status = ReminderDeliveryStatus.Pending;
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // 与另一条同时间投递冲突（唯一索引），放弃本次稍后提醒。
            return false;
        }

        return true;
    }

    /// <summary>
    /// 提醒日志：已触发/失败的投递记录，按计划时间倒序（内存排序，SQLite 兼容）。
    /// </summary>
    public async Task<IReadOnlyList<ReminderDeliveryResponse>> GetLogsAsync(
        Guid userId, Guid? eventId, int limit, CancellationToken cancellationToken)
    {
        var items = await _db.ReminderDeliveries
            .AsNoTracking()
            .Where(delivery => delivery.UserId == userId
                && (delivery.Status == ReminderDeliveryStatus.Triggered
                    || delivery.Status == ReminderDeliveryStatus.Failed)
                && (eventId == null || delivery.EventId == eventId))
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
            .OrderByDescending(item => item.ScheduledTime)
            .Take(limit)
            .ToList();
    }

    private async Task RebuildAffectedEventsAsync(Guid userId, CampusEventType eventType, CancellationToken cancellationToken)
    {
        var affectedEvents = await _db.CampusEvents
            .Where(campusEvent => campusEvent.EventType == eventType
                && campusEvent.Status == CampusEventStatus.Published
                && (campusEvent.OwnerUserId == userId
                    || (campusEvent.CourseOfferingId != null
                        && _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                            && enrollment.CourseOfferingId == campusEvent.CourseOfferingId
                            && enrollment.Status == EnrollmentStatus.Active))
                    || _db.EventSubscriptions.Any(subscription => subscription.EventId == campusEvent.Id
                        && subscription.UserId == userId
                        && subscription.Status == EventSubscriptionStatus.Active)))
            .ToListAsync(cancellationToken);

        foreach (var campusEvent in affectedEvents)
            await _reminderPlanner.RebuildAsync(campusEvent, userId, cancellationToken);
    }
}
