using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface IReminderPlanner
{
    Task RebuildAsync(CampusEvent campusEvent, Guid userId, CancellationToken cancellationToken);
    Task CancelAsync(Guid eventId, Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> GetRecipientIdsAsync(CampusEvent campusEvent, CancellationToken cancellationToken);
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

        // 调课/教室变化：发布即“立即提醒”，在锚点（新上课时间）之外再生成一条立刻可触发的投递记录。
        if (campusEvent.EventType == CampusEventType.ClassChange)
        {
            // SQLite 无法翻译 DateTimeOffset 比较，先投影后在内存判断（MVP 数据量小）。
            var immediateCandidates = await _db.ReminderDeliveries
                .Where(delivery => delivery.EventId == campusEvent.Id
                    && delivery.UserId == userId
                    && delivery.Channel == ReminderChannel.LocalNotification
                    && delivery.ReminderRuleId == null
                    && (delivery.Status == ReminderDeliveryStatus.Pending
                        || delivery.Status == ReminderDeliveryStatus.Scheduled))
                .Select(delivery => delivery.ScheduledTime)
                .ToListAsync(cancellationToken);

            if (!immediateCandidates.Any(scheduledTime => scheduledTime < anchor.Value))
            {
                _db.ReminderDeliveries.Add(new ReminderDelivery
                {
                    EventId = campusEvent.Id,
                    UserId = userId,
                    Channel = ReminderChannel.LocalNotification,
                    ScheduledTime = DateTimeOffset.UtcNow
                });
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// 事件收件人：
    /// - Personal：事件所有者本人；
    /// - Course：该课程全部活跃选课学生（考试/作业天然属于课程成员，无需订阅）；
    /// - Campus：主动订阅的用户（讲座需订阅才提醒）。
    /// </summary>
    public async Task<IReadOnlyList<Guid>> GetRecipientIdsAsync(CampusEvent campusEvent, CancellationToken cancellationToken)
    {
        if (campusEvent.Scope == EventScope.Personal)
        {
            return campusEvent.OwnerUserId is Guid ownerId ? new[] { ownerId } : Array.Empty<Guid>();
        }

        if (campusEvent.Scope == EventScope.Course)
        {
            if (campusEvent.CourseOfferingId is not Guid courseId)
                return Array.Empty<Guid>();
            return await _db.Enrollments
                .Where(enrollment => enrollment.CourseOfferingId == courseId
                    && enrollment.Status == EnrollmentStatus.Active)
                .Select(enrollment => enrollment.UserId)
                .ToListAsync(cancellationToken);
        }

        return await _db.EventSubscriptions
            .Where(subscription => subscription.EventId == campusEvent.Id
                && subscription.Status == EventSubscriptionStatus.Active)
            .Select(subscription => subscription.UserId)
            .ToListAsync(cancellationToken);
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
