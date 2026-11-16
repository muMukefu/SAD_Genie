using Genie.Api.Data;
using Genie.Api.DTOs.Events;
using Genie.Api.DTOs.Home;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface IHomeService
{
    Task<HomeTimelineResponse> GetTimelineAsync(Guid userId, int tzOffsetMinutes, CancellationToken cancellationToken);
}

public class HomeService : IHomeService
{
    private readonly GenieDbContext _db;
    private readonly ICampusEventService _eventService;

    public HomeService(GenieDbContext db, ICampusEventService eventService)
    {
        _db = db;
        _eventService = eventService;
    }

    public async Task<HomeTimelineResponse> GetTimelineAsync(Guid userId, int tzOffsetMinutes,
        CancellationToken cancellationToken)
    {
        var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
        var now = DateTimeOffset.UtcNow.ToOffset(offset);
        var dayStart = new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, offset);
        var dayEnd = dayStart.AddDays(1);

        var events = await _eventService.GetVisibleAsync(userId, null, null, null, null, null, null, cancellationToken);
        var activeEvents = events
            .Where(item => item.Status == CampusEventStatus.Published)
            .ToList();

        // 今天需要关注：今天截止的作业、今天开始的考试/讲座、临时调课、已订阅讲座等。
        var today = activeEvents
            .Where(item => (item.DueTime ?? item.StartTime) is DateTimeOffset anchor
                && anchor >= dayStart && anchor < dayEnd)
            .OrderBy(item => item.DueTime ?? item.StartTime)
            .ToList();

        // 即将发生：未来事件按时间+优先级排序，取前 20 条。
        var upcoming = activeEvents
            .Where(item => (item.DueTime ?? item.StartTime) is DateTimeOffset anchor && anchor >= now)
            .OrderBy(item => item.DueTime ?? item.StartTime)
            .ThenByDescending(item => item.Priority)
            .Take(20)
            .ToList();

        var nextClass = await GetNextClassAsync(userId, dayStart, cancellationToken);

        return new HomeTimelineResponse(today, upcoming, nextClass);
    }

    /// <summary>
    /// 下一节课：今天（按客户端时区）第一节课。
    /// 节次→时间的映射属于教学安排配置，当前由前端节次表完成；周次奇偶校验待学期开始周配置后支持。
    /// </summary>
    private async Task<NextClassResponse?> GetNextClassAsync(Guid userId, DateTimeOffset dayStart,
        CancellationToken cancellationToken)
    {
        var dayOfWeek = ((int)dayStart.DayOfWeek + 6) % 7 + 1; // 周一=1 … 周日=7
        const string note = "节次到时间的映射由前端节次表配置；周次奇偶与单双周校验将在配置学期开始周后支持";

        return await _db.CourseSchedules
            .AsNoTracking()
            .Where(schedule => schedule.DayOfWeek == dayOfWeek
                && _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                    && enrollment.CourseOfferingId == schedule.CourseOfferingId
                    && enrollment.Status == EnrollmentStatus.Active))
            .OrderBy(schedule => schedule.StartPeriod)
            .Select(schedule => new NextClassResponse(
                schedule.CourseOfferingId,
                schedule.CourseOffering.Name,
                schedule.DayOfWeek,
                schedule.StartPeriod,
                schedule.EndPeriod,
                schedule.Classroom,
                note))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
