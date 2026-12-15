using Genie.Api.Data;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

/// <summary>
/// 后台遗漏校验：保证提醒计划与事件/订阅状态一致，且幂等（重复执行不产生重复提醒）。
/// 职责（对应设计基线：后端只负责计划与校验，触发由客户端本地通知完成）：
/// 1. 已完成/已取消事件仍有待触发提醒 → 撤销；
/// 2. 同一事件+用户+计划时间+渠道存在重复投递 → 只保留一条；
/// 3. 生效事件有收件人但缺少任何活跃投递 → 重建计划。
/// </summary>
public interface IReminderSweepService
{
    Task SweepAsync(CancellationToken cancellationToken);
}

public class ReminderSweepService : IReminderSweepService
{
    private readonly GenieDbContext _db;
    private readonly IReminderPlanner _reminderPlanner;

    public ReminderSweepService(GenieDbContext db, IReminderPlanner reminderPlanner)
    {
        _db = db;
        _reminderPlanner = reminderPlanner;
    }

    public async Task SweepAsync(CancellationToken cancellationToken)
    {
        var classPlanner = new ClassReminderPlanner(_db);
        var users = await _db.Users.Select(item => item.Id).ToListAsync(cancellationToken);
        foreach (var userId in users) await classPlanner.SyncAsync(userId, cancellationToken);
        // 1) 已完成/已取消事件：撤销全部待触发提醒。
        var staleEventIds = await _db.Todos
            .Where(campusEvent => campusEvent.Status == TodoStatus.Completed
                || campusEvent.Status == TodoStatus.Cancelled)
            .Select(campusEvent => campusEvent.Id)
            .ToListAsync(cancellationToken);

        if (staleEventIds.Count > 0)
        {
            await _db.ReminderDeliveries
                .Where(delivery => staleEventIds.Contains(delivery.EventId)
                    && (delivery.Status == ReminderDeliveryStatus.Pending
                        || delivery.Status == ReminderDeliveryStatus.Scheduled))
                .ExecuteUpdateAsync(update => update.SetProperty(
                    delivery => delivery.Status, ReminderDeliveryStatus.Cancelled), cancellationToken);
        }

        // 2) 去重：同一 (事件, 用户, 计划时间, 渠道) 只保留最早一条。
        //    SQLite 不支持 DateTimeOffset 分组，投影到内存处理（MVP 数据量小）。
        var activeDeliveries = await _db.ReminderDeliveries
            .AsNoTracking()
            .Where(delivery => delivery.Status == ReminderDeliveryStatus.Pending
                || delivery.Status == ReminderDeliveryStatus.Scheduled)
            .Select(delivery => new { delivery.Id, delivery.EventId, delivery.UserId, delivery.ScheduledTime, delivery.Channel })
            .ToListAsync(cancellationToken);

        var duplicateIds = activeDeliveries
            .GroupBy(delivery => (delivery.EventId, delivery.UserId, delivery.ScheduledTime, delivery.Channel))
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.OrderBy(delivery => delivery.ScheduledTime).Skip(1))
            .Select(delivery => delivery.Id)
            .ToList();

        if (duplicateIds.Count > 0)
        {
            await _db.ReminderDeliveries
                .Where(delivery => duplicateIds.Contains(delivery.Id))
                .ExecuteUpdateAsync(update => update.SetProperty(
                    delivery => delivery.Status, ReminderDeliveryStatus.Cancelled), cancellationToken);
        }

        // 3) 遗漏：生效事件（未过期）的收件人缺少任何活跃投递 → 重建计划。
        var publishedEvents = await _db.Todos
            .Where(campusEvent => campusEvent.Status == TodoStatus.Published
                && (campusEvent.StartTime != null || campusEvent.DueTime != null))
            .ToListAsync(cancellationToken);

        foreach (var campusEvent in publishedEvents)
        {
            var anchor = campusEvent.DueTime ?? campusEvent.StartTime;
            if (anchor is null || anchor <= DateTimeOffset.UtcNow)
                continue;

            var recipientIds = await _reminderPlanner.GetRecipientIdsAsync(campusEvent, cancellationToken);
            foreach (var userId in recipientIds)
            {
                var hasActiveDelivery = await _db.ReminderDeliveries.AnyAsync(delivery =>
                    delivery.EventId == campusEvent.Id
                    && delivery.UserId == userId
                    && (delivery.Status == ReminderDeliveryStatus.Pending
                        || delivery.Status == ReminderDeliveryStatus.Scheduled),
                    cancellationToken);

                if (!hasActiveDelivery)
                    await _reminderPlanner.RebuildAsync(campusEvent, userId, cancellationToken);
            }
        }
    }
}
