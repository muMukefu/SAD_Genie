using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface IReminderPlanner
{
    Task RebuildAsync(Todo campusEvent, Guid userId, CancellationToken cancellationToken);
    Task CancelAsync(Guid eventId, Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> GetRecipientIdsAsync(Todo campusEvent, CancellationToken cancellationToken);
}

public class ReminderPlanner : IReminderPlanner
{
    private readonly GenieDbContext _db;

    public ReminderPlanner(GenieDbContext db) => _db = db;

    public async Task RebuildAsync(Todo campusEvent, Guid userId, CancellationToken cancellationToken)
    {
        var oldDeliveries = await _db.ReminderDeliveries
            .Where(delivery => delivery.EventId == campusEvent.Id
                && delivery.UserId == userId
                && (delivery.Status == ReminderDeliveryStatus.Pending
                    || delivery.Status == ReminderDeliveryStatus.Scheduled))
            .ToListAsync(cancellationToken);
        _db.ReminderDeliveries.RemoveRange(oldDeliveries);
        await _db.SaveChangesAsync(cancellationToken);

        if (campusEvent.Status is TodoStatus.Cancelled or TodoStatus.Completed)
        {
            return;
        }

        var anchor = campusEvent.DueTime ?? campusEvent.StartTime;
        if (anchor is null)
        {
            return;
        }

        var user = await _db.Users.AsNoTracking().SingleAsync(item => item.Id == userId, cancellationToken);
        var configuredRules = await _db.ReminderRules
            .Where(rule => rule.UserId == userId && rule.Type == campusEvent.Type && rule.Enabled)
            .ToListAsync(cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var offsets = DefaultOffsets(campusEvent.Type);
        // 新建或改期时若所有默认提前量都已错过，保留一次截止提醒。
        // 显式规则、渠道开关和免打扰仍然生效。
        if (configuredRules.Count == 0 && campusEvent.DueTime is { } dueTime && dueTime > now
            && offsets.Count > 0 && dueTime - now <= TimeSpan.FromMinutes(offsets.Min()))
            offsets = new[] { 0 };

        var plans = configuredRules.Count > 0
            ? configuredRules.Select(rule => (
                OffsetMinutes: rule.OffsetMinutes,
                Channel: rule.Channel,
                RuleId: (Guid?)rule.Id,
                RespectQuietHours: rule.RespectQuietHours))
            : offsets
                .Select(offset => (
                    OffsetMinutes: offset,
                    Channel: user.LocalNotificationsEnabled ? ReminderChannel.LocalNotification : ReminderChannel.InApp,
                    RuleId: (Guid?)null,
                    RespectQuietHours: true));

        var quietHours = await GetQuietHoursAsync(userId, cancellationToken);
        var plannedTimes = new HashSet<(DateTimeOffset, ReminderChannel)>();

        foreach (var plan in plans)
        {
            if (!ReminderPolicy.IsEnabled(user, plan.Channel)) continue;
            var scheduledTime = anchor.Value.AddMinutes(-plan.OffsetMinutes);
            if (plan.RespectQuietHours && quietHours is not null)
            {
                var shifted = ShiftOutOfQuietHours(scheduledTime, quietHours);
                scheduledTime = shifted != scheduledTime && campusEvent.DueTime is { } deadline && shifted >= deadline
                    ? BeforeQuietHours(scheduledTime, quietHours)
                    : shifted;
            }

            if (scheduledTime <= now ||
                (campusEvent.DueTime is { } due && scheduledTime > due))
                continue;

            // 免打扰顺延后不同提前量可能落到同一时刻，内存去重避免唯一索引冲突。
            if (!plannedTimes.Add((scheduledTime, plan.Channel)))
                continue;

            var existing = await _db.ReminderDeliveries.SingleOrDefaultAsync(delivery =>
                delivery.EventId == campusEvent.Id
                && delivery.UserId == userId
                && delivery.ScheduledTime == scheduledTime
                && delivery.Channel == plan.Channel,
                cancellationToken);

            if (existing?.Status == ReminderDeliveryStatus.Cancelled)
            {
                existing.Status = ReminderDeliveryStatus.Pending;
                existing.ReminderRuleId = plan.RuleId;
            }
            else if (existing == null)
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

    /// <summary>
    /// 事件收件人：
    /// - Personal：事件所有者本人；
    /// - Course：该课程全部活跃选课学生（考试/作业天然属于课程成员，无需订阅）；
    /// - Campus：主动订阅的用户（讲座需订阅才提醒）。
    /// </summary>
    public async Task<IReadOnlyList<Guid>> GetRecipientIdsAsync(Todo campusEvent, CancellationToken cancellationToken)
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
                    && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active)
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

    private sealed record QuietHours(int StartMinute, int EndMinute, int TimezoneOffsetMinutes);

    private async Task<QuietHours?> GetQuietHoursAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await _db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId && user.QuietHoursEnabled)
            .Select(user => new
            {
                user.QuietHoursStartMinute,
                user.QuietHoursEndMinute,
                user.TimezoneOffsetMinutes
            })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new QuietHours(row.QuietHoursStartMinute, row.QuietHoursEndMinute, row.TimezoneOffsetMinutes);
    }

    /// <summary>
    /// 落在免打扰时段内的计划时间顺延到窗口结束，避免丢弃提醒；支持跨午夜窗口。
    /// </summary>
    private static DateTimeOffset ShiftOutOfQuietHours(DateTimeOffset scheduledTime, QuietHours quietHours)
    {
        var offset = TimeSpan.FromMinutes(quietHours.TimezoneOffsetMinutes);
        var local = scheduledTime.ToOffset(offset);
        var minuteOfDay = local.Hour * 60 + local.Minute;

        var inQuietHours = quietHours.StartMinute < quietHours.EndMinute
            ? minuteOfDay >= quietHours.StartMinute && minuteOfDay < quietHours.EndMinute
            : minuteOfDay >= quietHours.StartMinute || minuteOfDay < quietHours.EndMinute;

        if (!inQuietHours)
            return scheduledTime;

        var windowEnd = new DateTimeOffset(local.Year, local.Month, local.Day,
            quietHours.EndMinute / 60, quietHours.EndMinute % 60, 0, offset);
        if (windowEnd <= local)
            windowEnd = windowEnd.AddDays(1);

        return windowEnd;
    }

    // 顺延会越过截止时间时，尝试在这次免打扰开始前一分钟提醒。
    // 若该时刻已过去，调用方会跳过，避免生成截止后的提醒。
    private static DateTimeOffset BeforeQuietHours(DateTimeOffset scheduledTime, QuietHours quietHours)
    {
        var offset = TimeSpan.FromMinutes(quietHours.TimezoneOffsetMinutes);
        var local = scheduledTime.ToOffset(offset);
        var start = new DateTimeOffset(local.Year, local.Month, local.Day,
            quietHours.StartMinute / 60, quietHours.StartMinute % 60, 0, offset);
        if (quietHours.StartMinute > quietHours.EndMinute &&
            local.Hour * 60 + local.Minute < quietHours.EndMinute)
            start = start.AddDays(-1);
        return start.AddMinutes(-1);
    }

    private static IReadOnlyList<int> DefaultOffsets(TodoType type) => type switch
    {
        TodoType.Assignment => new[] { 1440, 360 },
        TodoType.Exam => new[] { 10080, 1440, 120 },
        TodoType.Defense => new[] { 4320, 1440, 120 },
        TodoType.Lecture => new[] { 1440, 60 },
        TodoType.Custom => new[] { 1440 },
        _ => Array.Empty<int>()
    };
}
