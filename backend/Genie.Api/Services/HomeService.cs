using Genie.Api.Common;
using Genie.Api.Data;
using Genie.Api.DTOs.Events;
using Genie.Api.DTOs.Home;
using Genie.Api.Enums;
using Genie.Api.Services.Ics;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface IHomeService
{
    Task<HomeTimelineResponse> GetTimelineAsync(Guid userId, int tzOffsetMinutes, CancellationToken cancellationToken);

    /// <summary>
    /// 首页日程：按天返回未来 <paramref name="days"/> 天的课程与待办，待办可按类型过滤。
    /// 课程需按教学周锚点换算具体日期，未导入过课表的学期会出现在 MissingCalendars。
    /// </summary>
    Task<HomeAgendaResponse> GetAgendaAsync(Guid userId, int tzOffsetMinutes, int days, TodoType? type,
        CancellationToken cancellationToken);
}

public class HomeService : IHomeService
{
    private readonly GenieDbContext _db;
    private readonly ITodoService _eventService;

    public HomeService(GenieDbContext db, ITodoService eventService)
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
            .Where(item => item.Status == TodoStatus.Published)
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
    /// 首页日程：按天分组的课程 + 待办。
    /// 课程只有「周几 + 第几周」，必须用该学期的教学周锚点（第一教学周周一）换算成具体日期；
    /// 没有锚点的学期不臆造日期，而是列进 MissingCalendars 让前端提示先导入课表。
    /// </summary>
    public async Task<HomeAgendaResponse> GetAgendaAsync(Guid userId, int tzOffsetMinutes, int days,
        TodoType? type, CancellationToken cancellationToken)
    {
        days = Math.Clamp(days, 1, 7);
        var offset = TimeSpan.FromMinutes(tzOffsetMinutes);
        var now = DateTimeOffset.UtcNow.ToOffset(offset);
        var from = DateOnly.FromDateTime(now.DateTime);
        var to = from.AddDays(days - 1);
        var rangeStart = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), offset);
        var rangeEnd = rangeStart.AddDays(days);

        // 1) 课程：本人选课的所有排课 + 该学期的教学周锚点
        var schedules = await _db.CourseSchedules
            .AsNoTracking()
            .Where(schedule => _db.Enrollments.Any(enrollment => enrollment.UserId == userId
                && enrollment.CourseOfferingId == schedule.CourseOfferingId
                && enrollment.Status == EnrollmentStatus.Active))
            .Select(schedule => new
            {
                schedule.Id,
                schedule.CourseOfferingId,
                schedule.DayOfWeek,
                schedule.StartPeriod,
                schedule.EndPeriod,
                schedule.StartWeek,
                schedule.EndWeek,
                schedule.WeekPattern,
                schedule.CustomWeeks,
                schedule.Classroom,
                CourseName = schedule.CourseOffering.Name,
                Teacher = schedule.CourseOffering.Teacher,
                AcademicYear = schedule.CourseOffering.AcademicYear,
                Semester = schedule.CourseOffering.Semester
            })
            .ToListAsync(cancellationToken);

        var anchors = (await _db.TermCalendars
                .AsNoTracking()
                .Where(calendar => calendar.UserId == userId)
                .ToListAsync(cancellationToken))
            .ToDictionary(calendar => (calendar.AcademicYear, calendar.Semester),
                calendar => calendar.FirstWeekMonday);

        var missing = new HashSet<string>();

        // 2) 按天展开：先筛出有锚点的排课，再逐天判断该周是否生效
        var classesByDate = new Dictionary<DateOnly, List<AgendaClassResponse>>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            var dayOfWeek = ((int)date.DayOfWeek + 6) % 7 + 1;
            var classes = new List<AgendaClassResponse>();

            foreach (var schedule in schedules.Where(item => item.DayOfWeek == dayOfWeek))
            {
                var term = (schedule.AcademicYear, SemesterNormalizer.Normalize(schedule.Semester));
                if (!anchors.TryGetValue(term, out var firstMonday))
                {
                    missing.Add($"{schedule.AcademicYear} · {term.Item2}");
                    continue;
                }

                var week = (date.DayNumber - firstMonday.DayNumber) / 7 + 1;
                if (week < 1 || !ActiveInWeek(schedule.StartWeek, schedule.EndWeek,
                        schedule.WeekPattern, schedule.CustomWeeks, week))
                    continue;

                var startSlot = TongjiPeriodTable.Periods.FirstOrDefault(item => item.No == schedule.StartPeriod);
                var endSlot = TongjiPeriodTable.Periods.FirstOrDefault(item => item.No == schedule.EndPeriod);
                if (startSlot is null || endSlot is null)
                    continue;

                classes.Add(new AgendaClassResponse(
                    schedule.CourseOfferingId, schedule.Id, schedule.CourseName, schedule.Teacher,
                    schedule.Classroom, schedule.DayOfWeek, schedule.StartPeriod, schedule.EndPeriod, week,
                    new DateTimeOffset(date.ToDateTime(startSlot.Start), offset),
                    new DateTimeOffset(date.ToDateTime(endSlot.End), offset)));
            }

            classesByDate[date] = classes.OrderBy(item => item.StartPeriod).ToList();
        }

        // 3) 待办：复用可见性规则，按类型过滤后落到各自日期
        var events = await _eventService.GetVisibleAsync(userId, type, null, null, null, null, null, cancellationToken);
        var todosByDate = events
            .Where(item => item.Status == TodoStatus.Published)
            .Select(item => new { Item = item, Anchor = item.DueTime ?? item.StartTime })
            .Where(pair => pair.Anchor is DateTimeOffset anchor && anchor >= rangeStart && anchor < rangeEnd)
            .GroupBy(pair => DateOnly.FromDateTime(pair.Anchor!.Value.ToOffset(offset).DateTime))
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<TodoResponse>)group
                    .OrderBy(pair => pair.Anchor)
                    .Select(pair => pair.Item)
                    .ToList());

        var dayList = new List<AgendaDayResponse>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            dayList.Add(new AgendaDayResponse(
                date,
                ((int)date.DayOfWeek + 6) % 7 + 1,
                classesByDate[date],
                todosByDate.TryGetValue(date, out var todos) ? todos : Array.Empty<TodoResponse>()));
        }

        return new HomeAgendaResponse(from, to, days, dayList, missing.OrderBy(item => item, StringComparer.Ordinal).ToList());
    }

    /// <summary>某条排课在指定教学周是否生效（与前端 weeks.ts 的判定保持一致）。</summary>
    private static bool ActiveInWeek(int startWeek, int endWeek, WeekPattern pattern, string? customWeeks, int week)
    {
        if (week < startWeek || week > endWeek) return false;
        return pattern switch
        {
            WeekPattern.Every => true,
            WeekPattern.Odd => week % 2 == 1,
            WeekPattern.Even => week % 2 == 0,
            WeekPattern.Custom => (customWeeks ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Any(value => int.TryParse(value.Trim(), out var number) && number == week),
            _ => false
        };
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
