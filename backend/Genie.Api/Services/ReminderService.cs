using Genie.Api.Common;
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
    Task<ReminderSettingsResponse?> GetSettingsAsync(Guid userId, CancellationToken cancellationToken);
    Task<ReminderSettingsResponse?> UpdateSettingsAsync(Guid userId, UpdateReminderSettingsRequest request, CancellationToken cancellationToken);
}

public class ReminderService : IReminderService
{
    private readonly GenieDbContext _db;
    private readonly IReminderPlanner _reminderPlanner;
    private readonly ClassReminderPlanner _classes;

    public ReminderService(GenieDbContext db, IReminderPlanner reminderPlanner)
    {
        _db = db;
        _classes = new ClassReminderPlanner(db);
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
                delivery.Event.Type,
                delivery.Channel,
                delivery.ScheduledTime,
                delivery.Status))
            .ToListAsync(cancellationToken);

        // SQLite 不支持 DateTimeOffset 排序，MVP 数据量小，内存排序。
        await _classes.SyncAsync(userId, cancellationToken);
        var user = await _db.Users.AsNoTracking().SingleAsync(item => item.Id == userId, cancellationToken);
        return items.Concat(await _classes.ListAsync(userId, false, cancellationToken))
            .Where(item => ReminderPolicy.IsEnabled(user, item.Channel)).OrderBy(item => item.ScheduledTime).ToList();
    }

    public async Task<bool> MarkTriggeredAsync(Guid userId, Guid deliveryId, CancellationToken cancellationToken)
    {
        var delivery = await _db.ReminderDeliveries.Include(item => item.User)
            .SingleOrDefaultAsync(item => item.Id == deliveryId && item.UserId == userId, cancellationToken);
        if (delivery is null)
        {
            await _classes.SyncAsync(userId, cancellationToken);
            var lesson = await _db.ClassReminderDeliveries.Include(item => item.User)
                .SingleOrDefaultAsync(item => item.Id == deliveryId && item.UserId == userId, cancellationToken);
            if (lesson is null || lesson.Status is not (ReminderDeliveryStatus.Pending or ReminderDeliveryStatus.Scheduled)
                || !ReminderPolicy.IsEnabled(lesson.User, lesson.Channel)) return false;
            lesson.Status = ReminderDeliveryStatus.Triggered;
            lesson.ActualTime = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        if (!ReminderPolicy.IsEnabled(delivery.User, delivery.Channel) || delivery.Status is not (ReminderDeliveryStatus.Pending or ReminderDeliveryStatus.Scheduled))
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
            .OrderBy(rule => rule.Type)
            .ThenBy(rule => rule.OffsetMinutes)
            .ToListAsync(cancellationToken);

        return rules.Select(rule => new ReminderRuleResponse(
            rule.Id, rule.Type, rule.OffsetMinutes, rule.Channel, rule.Enabled, rule.RespectQuietHours)).ToList();
    }

    /// <summary>
    /// 整体替换某事件类型的提醒规则，并重建该用户受影响事件的提醒计划。
    /// </summary>
    public async Task<IReadOnlyList<ReminderRuleResponse>> ReplaceRulesAsync(Guid userId,
        UpsertReminderRulesRequest request, CancellationToken cancellationToken)
    {
        var existing = await _db.ReminderRules
            .Where(rule => rule.UserId == userId && rule.Type == request.Type)
            .ToListAsync(cancellationToken);
        _db.ReminderRules.RemoveRange(existing);

        var newRules = request.Rules
            .DistinctBy(rule => (rule.OffsetMinutes, rule.Channel))
            .Select(rule => new ReminderRule
            {
                UserId = userId,
                Type = request.Type,
                OffsetMinutes = rule.OffsetMinutes,
                Channel = rule.Channel
            })
            .ToList();
        _db.ReminderRules.AddRange(newRules);
        await _db.SaveChangesAsync(cancellationToken);

        await RebuildAffectedEventsAsync(userId, request.Type, cancellationToken);

        return newRules.Select(rule => new ReminderRuleResponse(
            rule.Id, rule.Type, rule.OffsetMinutes, rule.Channel, rule.Enabled, rule.RespectQuietHours)).ToList();
    }

    public async Task<bool> SnoozeAsync(Guid userId, Guid deliveryId, int snoozeMinutes, CancellationToken cancellationToken)
    {
        var delivery = await _db.ReminderDeliveries.Include(item => item.User)
            .SingleOrDefaultAsync(item => item.Id == deliveryId && item.UserId == userId, cancellationToken);
        if (delivery is null)
        {
            await _classes.SyncAsync(userId, cancellationToken);
            var lesson = await _db.ClassReminderDeliveries.Include(item => item.User)
                .SingleOrDefaultAsync(item => item.Id == deliveryId && item.UserId == userId, cancellationToken);
            if (lesson is null || lesson.Status is not (ReminderDeliveryStatus.Pending or ReminderDeliveryStatus.Scheduled)
                || !ReminderPolicy.IsEnabled(lesson.User, lesson.Channel)) return false;
            var next = ReminderPolicy.ApplyQuietHours(lesson.User, DateTimeOffset.UtcNow.AddMinutes(snoozeMinutes));
            if (next >= lesson.ClassStartTime) return false;
            lesson.ScheduledTime = next;
            await _db.SaveChangesAsync(cancellationToken);
            return true;
        }
        if (!ReminderPolicy.IsEnabled(delivery.User, delivery.Channel)
            || delivery.Status is not (ReminderDeliveryStatus.Pending or ReminderDeliveryStatus.Scheduled)) return false;

        delivery.ScheduledTime = ReminderPolicy.ApplyQuietHours(delivery.User, DateTimeOffset.UtcNow.AddMinutes(snoozeMinutes));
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
        var items = await _db.ReminderDeliveries.IgnoreQueryFilters()
            .AsNoTracking()
            .Where(delivery => delivery.UserId == userId
                && (delivery.Status == ReminderDeliveryStatus.Triggered
                    || delivery.Status == ReminderDeliveryStatus.Failed)
                && (eventId == null || delivery.EventId == eventId))
            .Select(delivery => new ReminderDeliveryResponse(
                delivery.Id,
                delivery.EventId,
                delivery.Event.Title,
                delivery.Event.Type,
                delivery.Channel,
                delivery.ScheduledTime,
                delivery.Status))
            .ToListAsync(cancellationToken);

        return items.Concat(eventId is null ? await _classes.ListAsync(userId, true, cancellationToken) : Array.Empty<ReminderDeliveryResponse>())
            .OrderByDescending(item => item.ScheduledTime)
            .Take(limit)
            .ToList();
    }

    /// <summary>
    /// 免打扰设置：取当前用户配置（不存在用户时返回 null，由控制器转 404）。
    /// </summary>
    public async Task<ReminderSettingsResponse?> GetSettingsAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await _db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);

        return user is null ? null : ToSettingsResponse(user);
    }

    /// <summary>
    /// 更新免打扰设置；若时段相关字段发生变化，重建该用户的提醒计划以立即生效。
    /// </summary>
    public async Task<ReminderSettingsResponse?> UpdateSettingsAsync(Guid userId,
        UpdateReminderSettingsRequest request, CancellationToken cancellationToken)
    {
        var user = await _db.Users.SingleOrDefaultAsync(item => item.Id == userId, cancellationToken);
        if (user is null)
            return null;

        var startMinute = request.QuietHoursStartHour * 60 + request.QuietHoursStartMinute;
        var endMinute = request.QuietHoursEndHour * 60 + request.QuietHoursEndMinute;

        var changed = user.QuietHoursEnabled != request.QuietHoursEnabled
            || user.QuietHoursStartMinute != startMinute
            || user.QuietHoursEndMinute != endMinute;

        user.QuietHoursEnabled = request.QuietHoursEnabled;
        user.QuietHoursStartMinute = startMinute;
        user.QuietHoursEndMinute = endMinute;
        user.InAppRemindersEnabled = request.InAppRemindersEnabled ?? user.InAppRemindersEnabled;
        user.LocalNotificationsEnabled = request.LocalNotificationsEnabled ?? user.LocalNotificationsEnabled;
        if (request.ClassRemindersEnabled.HasValue)
        {
            user.ClassRemindersEnabled = request.ClassRemindersEnabled.Value;
            user.ReminderAcademicYear = request.ReminderAcademicYear;
            user.ReminderSemester = string.IsNullOrWhiteSpace(request.ReminderSemester) ? null :
                SemesterNormalizer.Normalize(request.ReminderSemester);
            if (request.FirstWeekMonday is DateOnly anchor && !string.IsNullOrWhiteSpace(user.ReminderAcademicYear)
                && !string.IsNullOrWhiteSpace(user.ReminderSemester))
            {
                var term = (await _db.TermCalendars.Where(t => t.UserId == userId &&
                    t.AcademicYear == user.ReminderAcademicYear).ToListAsync(cancellationToken))
                    .FirstOrDefault(t => SemesterNormalizer.Same(t.Semester, user.ReminderSemester));
                if (term == null)
                    term = _db.TermCalendars.Add(new TermCalendar { UserId = userId,
                        AcademicYear = user.ReminderAcademicYear, Semester = user.ReminderSemester }).Entity;
                if (term.FirstWeekMonday != anchor)
                {
                    term.FirstWeekMonday = anchor;
                    term.ScheduleRevision++;
                }
            }
            user.FirstWeekMonday = request.FirstWeekMonday;
            user.ClassReminderOffsetMinutes = request.ClassReminderOffsetMinutes;
            user.ClassReminderChannel = request.ClassReminderChannel;
        }
        user.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        changed = changed || request.InAppRemindersEnabled.HasValue || request.LocalNotificationsEnabled.HasValue;
        if (changed)
        {
            foreach (var type in Enum.GetValues<TodoType>())
                await RebuildAffectedEventsAsync(userId, type, cancellationToken);
        }

        await _classes.SyncAsync(userId, cancellationToken);
        return ToSettingsResponse(user);
    }

    private static ReminderSettingsResponse ToSettingsResponse(User user) => new(
        user.QuietHoursEnabled,
        user.QuietHoursStartMinute / 60,
        user.QuietHoursStartMinute % 60,
        user.QuietHoursEndMinute / 60,
        user.QuietHoursEndMinute % 60,
        user.InAppRemindersEnabled, user.LocalNotificationsEnabled, user.ClassRemindersEnabled,
        user.ReminderAcademicYear, user.ReminderSemester, user.FirstWeekMonday,
        user.ClassReminderOffsetMinutes, user.ClassReminderChannel);

    private async Task RebuildAffectedEventsAsync(Guid userId, TodoType type, CancellationToken cancellationToken)
    {
        var affectedEvents = await _db.Todos
            .Where(campusEvent => campusEvent.Type == type
                && campusEvent.Status == TodoStatus.Published
                && (campusEvent.OwnerUserId == userId
                    || (campusEvent.CourseOfferingId != null
                        && _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                            && enrollment.CourseOfferingId == campusEvent.CourseOfferingId
                            && enrollment.IsConfirmed && enrollment.Status == EnrollmentStatus.Active))
                    || _db.EventSubscriptions.Any(subscription => subscription.EventId == campusEvent.Id
                        && subscription.UserId == userId
                        && subscription.Status == EventSubscriptionStatus.Active)))
            .ToListAsync(cancellationToken);

        foreach (var campusEvent in affectedEvents)
            await _reminderPlanner.RebuildAsync(campusEvent, userId, cancellationToken);
    }
}
