using Genie.Api.Data;
using Genie.Api.Common;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface ICampusEventService
{
    Task<IReadOnlyList<CampusEventResponse>> GetVisibleAsync(Guid userId, CampusEventType? type,
        DateTimeOffset? from, DateTimeOffset? to, Guid? courseId, EventScope? scope,
        CampusEventStatus? status, CancellationToken cancellationToken);
    Task<CampusEventResponse?> GetAsync(Guid userId, Guid eventId, CancellationToken cancellationToken);
    Task<CampusEventResponse> CreateAsync(Guid userId, CreateCampusEventRequest request, CancellationToken cancellationToken);
    Task<CampusEventResponse?> UpdateAsync(Guid userId, Guid eventId, UpdateCampusEventRequest request, CancellationToken cancellationToken);
    Task<CampusEventResponse?> CompleteAsync(Guid userId, Guid eventId, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid userId, Guid eventId, CancellationToken cancellationToken);
    Task<bool> SubscribeAsync(Guid userId, Guid eventId, CancellationToken cancellationToken);
    Task<bool> UnsubscribeAsync(Guid userId, Guid eventId, CancellationToken cancellationToken);
}

public class CampusEventService : ICampusEventService
{
    private readonly GenieDbContext _db;
    private readonly IReminderPlanner _reminderPlanner;

    public CampusEventService(GenieDbContext db, IReminderPlanner reminderPlanner)
    {
        _db = db;
        _reminderPlanner = reminderPlanner;
    }

    public async Task<IReadOnlyList<CampusEventResponse>> GetVisibleAsync(Guid userId, CampusEventType? type,
        DateTimeOffset? from, DateTimeOffset? to, Guid? courseId, EventScope? scope,
        CampusEventStatus? status, CancellationToken cancellationToken)
    {
        var query = VisibleQuery(userId).AsNoTracking();
        if (type is not null)
            query = query.Where(campusEvent => campusEvent.EventType == type);
        if (courseId is not null)
            query = query.Where(campusEvent => campusEvent.CourseOfferingId == courseId);

        // SQLite 无法翻译 DateTimeOffset 的范围比较与排序；MVP 数据量较小，先投影后在内存过滤。
        // 切换 PostgreSQL 后可将这部分下推到数据库。
        var items = await Project(query, userId).ToListAsync(cancellationToken);
        return items
            .Where(item => scope is null || item.Scope == scope)
            .Where(item => status is null || item.Status == status)
            .Where(item => from is null || (item.DueTime ?? item.StartTime) >= from)
            .Where(item => to is null || (item.DueTime ?? item.StartTime) <= to)
            .OrderBy(item => item.DueTime ?? item.StartTime)
            .ToList();
    }

    public async Task<CampusEventResponse?> GetAsync(Guid userId, Guid eventId, CancellationToken cancellationToken)
    {
        return await Project(VisibleQuery(userId).AsNoTracking().Where(campusEvent => campusEvent.Id == eventId), userId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<CampusEventResponse> CreateAsync(Guid userId, CreateCampusEventRequest request,
        CancellationToken cancellationToken)
    {
        await EnsureCourseAccessAsync(userId, request.Scope, request.CourseOfferingId, cancellationToken);

        var campusEvent = new CampusEvent
        {
            EventType = request.EventType,
            Scope = request.Scope,
            Title = request.Title.Trim(),
            Description = request.Description?.Trim(),
            StartTime = request.StartTime,
            EndTime = request.EndTime,
            DueTime = request.DueTime,
            Location = request.Location?.Trim(),
            Priority = request.Priority,
            CourseOfferingId = request.Scope == EventScope.Course ? request.CourseOfferingId : null,
            OwnerUserId = request.Scope == EventScope.Personal ? userId : null,
            CreatedByUserId = userId,
            SourceType = request.SourceType,
            SourceUrl = request.SourceUrl?.Trim(),
            LastVerifiedAt = request.SourceType == EventSourceType.Manual ? DateTimeOffset.UtcNow : null
        };

        _db.CampusEvents.Add(campusEvent);
        await _db.SaveChangesAsync(cancellationToken);

        // 讲座（校园范围）由创建者默认订阅；课程事件面向全体选课学生、个人事件只属于本人，均无需订阅。
        if (campusEvent.Scope == EventScope.Campus)
        {
            _db.EventSubscriptions.Add(new EventSubscription
            {
                EventId = campusEvent.Id,
                UserId = userId,
                Status = EventSubscriptionStatus.Active
            });
            await _db.SaveChangesAsync(cancellationToken);
        }

        // 为全部收件人生成提醒计划：课程事件会覆盖所有选课学生。
        var recipientIds = await _reminderPlanner.GetRecipientIdsAsync(campusEvent, cancellationToken);
        foreach (var recipientId in recipientIds)
            await _reminderPlanner.RebuildAsync(campusEvent, recipientId, cancellationToken);

        return (await GetAsync(userId, campusEvent.Id, cancellationToken))!;
    }

    public async Task<CampusEventResponse?> UpdateAsync(Guid userId, Guid eventId, UpdateCampusEventRequest request,
        CancellationToken cancellationToken)
    {
        var campusEvent = await _db.CampusEvents.SingleOrDefaultAsync(item => item.Id == eventId, cancellationToken);
        if (campusEvent is null || campusEvent.CreatedByUserId != userId)
            return null;

        await EnsureCourseAccessAsync(userId, request.Scope, request.CourseOfferingId, cancellationToken);

        var previousRecipientIds = await _reminderPlanner.GetRecipientIdsAsync(campusEvent, cancellationToken);
        foreach (var recipientId in previousRecipientIds)
            await _reminderPlanner.CancelAsync(campusEvent.Id, recipientId, cancellationToken);

        campusEvent.EventType = request.EventType;
        campusEvent.Scope = request.Scope;
        campusEvent.Title = request.Title.Trim();
        campusEvent.Description = request.Description?.Trim();
        campusEvent.StartTime = request.StartTime;
        campusEvent.EndTime = request.EndTime;
        campusEvent.DueTime = request.DueTime;
        campusEvent.Location = request.Location?.Trim();
        campusEvent.Priority = request.Priority;
        campusEvent.CourseOfferingId = request.Scope == EventScope.Course ? request.CourseOfferingId : null;
        campusEvent.OwnerUserId = request.Scope == EventScope.Personal ? userId : null;
        campusEvent.SourceType = request.SourceType;
        campusEvent.SourceUrl = request.SourceUrl?.Trim();
        campusEvent.Status = request.Status;
        campusEvent.UpdatedAt = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(cancellationToken);

        var recipientIds = await _reminderPlanner.GetRecipientIdsAsync(campusEvent, cancellationToken);
        foreach (var recipientId in recipientIds)
            await _reminderPlanner.RebuildAsync(campusEvent, recipientId, cancellationToken);

        return await GetAsync(userId, campusEvent.Id, cancellationToken);
    }

    /// <summary>
    /// 标记事件完成：仅创建者或事件所有者可操作；完成后撤销全部待触发提醒。
    /// </summary>
    public async Task<CampusEventResponse?> CompleteAsync(Guid userId, Guid eventId, CancellationToken cancellationToken)
    {
        var campusEvent = await _db.CampusEvents.SingleOrDefaultAsync(item => item.Id == eventId, cancellationToken);
        if (campusEvent is null || (campusEvent.CreatedByUserId != userId && campusEvent.OwnerUserId != userId))
            return null;

        if (campusEvent.Status != CampusEventStatus.Completed)
        {
            campusEvent.Status = CampusEventStatus.Completed;
            campusEvent.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            await _db.ReminderDeliveries
                .Where(delivery => delivery.EventId == eventId
                    && (delivery.Status == ReminderDeliveryStatus.Pending
                        || delivery.Status == ReminderDeliveryStatus.Scheduled))
                .ExecuteUpdateAsync(update => update.SetProperty(
                    delivery => delivery.Status, ReminderDeliveryStatus.Cancelled), cancellationToken);
        }

        return await GetAsync(userId, eventId, cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid eventId, CancellationToken cancellationToken)
    {
        var campusEvent = await _db.CampusEvents.SingleOrDefaultAsync(item => item.Id == eventId, cancellationToken);
        if (campusEvent is null || campusEvent.CreatedByUserId != userId)
            return false;
        _db.CampusEvents.Remove(campusEvent);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> SubscribeAsync(Guid userId, Guid eventId, CancellationToken cancellationToken)
    {
        var campusEvent = await VisibleQuery(userId).SingleOrDefaultAsync(item => item.Id == eventId, cancellationToken);
        if (campusEvent is null)
            return false;

        // 订阅仅适用于校园讲座：课程事件面向全体选课成员，个人事件只属于本人。
        if (campusEvent.Scope != EventScope.Campus)
        {
            throw new DomainException(campusEvent.Scope == EventScope.Course
                ? "课程事件无需订阅，加入课程后会自动接收提醒"
                : "个人事件无需订阅");
        }

        var subscription = await _db.EventSubscriptions
            .SingleOrDefaultAsync(item => item.EventId == eventId && item.UserId == userId, cancellationToken);
        if (subscription is null)
        {
            _db.EventSubscriptions.Add(new EventSubscription { EventId = eventId, UserId = userId });
        }
        else
        {
            subscription.Status = EventSubscriptionStatus.Active;
            subscription.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _reminderPlanner.RebuildAsync(campusEvent, userId, cancellationToken);
        return true;
    }

    public async Task<bool> UnsubscribeAsync(Guid userId, Guid eventId, CancellationToken cancellationToken)
    {
        var campusEvent = await _db.CampusEvents.SingleOrDefaultAsync(item => item.Id == eventId, cancellationToken);
        if (campusEvent is null || campusEvent.Scope != EventScope.Campus)
            throw new DomainException("仅校园讲座支持取消订阅");

        var subscription = await _db.EventSubscriptions
            .SingleOrDefaultAsync(item => item.EventId == eventId && item.UserId == userId, cancellationToken);
        if (subscription is null)
            return false;
        subscription.Status = EventSubscriptionStatus.Cancelled;
        subscription.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await _reminderPlanner.CancelAsync(eventId, userId, cancellationToken);
        return true;
    }

    private IQueryable<CampusEvent> VisibleQuery(Guid userId)
    {
        return _db.CampusEvents.Where(campusEvent =>
            campusEvent.Scope == EventScope.Campus
            || campusEvent.OwnerUserId == userId
            || (campusEvent.CourseOfferingId != null
                && _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                    && enrollment.CourseOfferingId == campusEvent.CourseOfferingId
                    && enrollment.Status == EnrollmentStatus.Active)));
    }

    private IQueryable<CampusEventResponse> Project(IQueryable<CampusEvent> query, Guid userId)
    {
        return query.Select(campusEvent => new CampusEventResponse(
            campusEvent.Id,
            campusEvent.EventType,
            campusEvent.Scope,
            campusEvent.Title,
            campusEvent.Description,
            campusEvent.StartTime,
            campusEvent.EndTime,
            campusEvent.DueTime,
            campusEvent.Location,
            campusEvent.Priority,
            campusEvent.Status,
            campusEvent.SourceType,
            campusEvent.SourceUrl,
            campusEvent.LastVerifiedAt,
            campusEvent.CourseOfferingId,
            campusEvent.CourseOffering != null ? campusEvent.CourseOffering.Name : null,
            campusEvent.Scope == EventScope.Course
                ? _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                    && enrollment.CourseOfferingId == campusEvent.CourseOfferingId
                    && enrollment.Status == EnrollmentStatus.Active)
                : campusEvent.Subscriptions.Any(subscription => subscription.UserId == userId
                    && subscription.Status == EventSubscriptionStatus.Active),
            campusEvent.UpdatedAt));
    }

    private async Task EnsureCourseAccessAsync(Guid userId, EventScope scope, Guid? courseId,
        CancellationToken cancellationToken)
    {
        if (scope != EventScope.Course)
            return;
        var enrolled = await _db.Enrollments.AnyAsync(enrollment => enrollment.UserId == userId
            && enrollment.CourseOfferingId == courseId
            && enrollment.Status == EnrollmentStatus.Active, cancellationToken);
        if (!enrolled)
            throw new DomainException("只能为已加入的课程创建事件");
    }
}
