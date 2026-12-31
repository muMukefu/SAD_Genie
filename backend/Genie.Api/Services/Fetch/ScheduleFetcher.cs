using System.Net;
using Genie.Api.DTOs.Courses;
using Genie.Api.Services.Ics;
using Microsoft.Extensions.Caching.Memory;

namespace Genie.Api.Services.Fetch;

/// <summary>学号 + IAM 密码抓取同济教务课表，返回与 .ics 导入同结构的草稿。</summary>
public interface IScheduleFetcher
{
    /// <summary>
    /// 抓取并清洗为课程草稿（不入库）。指定方式优先级：calendarId（精确数字）> termName（按名称后台匹配）> 都空则当前学期。
    /// 密码仅内存使用，用完即弃。
    /// </summary>
    Task<IcsParseResult> FetchAsync(Guid userId, string studentId, string password,
        int? calendarId = null, string? termName = null, CancellationToken ct = default);

    /// <summary>拉取可选学期列表（供前端下拉选择，含是否当前学期标记）。</summary>
    Task<IReadOnlyList<UrpTermOption>> GetTermsAsync(Guid userId, string studentId, string password,
        CancellationToken ct = default);
}

/// <summary>
/// 编排：会话缓存（24h，内存）→ 登录 → 抓校历/节假日/课表 → 清洗聚合。
/// 会话以 userId + 学号为 key 缓存于 IMemoryCache，失效或校验失败时用密码重新登录。
/// </summary>
internal class ScheduleFetcher : IScheduleFetcher
{
    private readonly IMemoryCache _cache;
    private readonly bool _cacheSessions;
    private readonly TongjiAuthClient _auth;
    private readonly TongjiScheduleClient _schedule;

    public ScheduleFetcher(IMemoryCache cache, TongjiAuthClient auth, TongjiScheduleClient schedule, IHostEnvironment environment)
    {
        _cacheSessions = !environment.IsEnvironment("Showcase");
        _cache = cache;
        _auth = auth;
        _schedule = schedule;
    }

    public async Task<IcsParseResult> FetchAsync(Guid userId, string studentId, string password,
        int? calendarId = null, string? termName = null, CancellationToken ct = default)
    {
        var session = await GetOrCreateSessionAsync(userId, studentId, password, ct);
        using var client = CreateClientFor(session);

        // 1) 确定学期校历，优先级：
        //    calendarId（下拉框 value，精确数字）> termName（下拉框传名称，后台匹配出数字）> 都空则当前学期
        TongjiRawCalendar cal;
        string displayName;
        if (calendarId is int cid)
        {
            var list = await _schedule.GetCalendarListAsync(client, session);
            cal = list.FirstOrDefault(c => (c.Id ?? c.CalendarId) == cid)
                  ?? throw new InvalidOperationException($"未找到学期 ID={cid}");
            displayName = BuildTermName(cal);
        }
        else if (!string.IsNullOrWhiteSpace(termName))
        {
            var list = await _schedule.GetCalendarListAsync(client, session);
            cal = list.FirstOrDefault(c => MatchesTermName(c, termName))
                  ?? throw new InvalidOperationException($"未找到学期：{termName.Trim()}");
            displayName = BuildTermName(cal);
        }
        else
        {
            // currentTermCalendar 的 data 顶层是 { simpleName, calendarId, schoolCalendar:{...} }，
            // 真正的学期 id / 起始日 / 年份都在 schoolCalendar 子对象里（对齐 wizard.py:92）。
            var calResp = await _schedule.GetCurrentTermCalendarAsync(client, session);
            cal = calResp.SchoolCalendar
                ?? throw new InvalidOperationException("校历数据缺少 schoolCalendar");
            displayName = calResp.SimpleName ?? calResp.TermName ?? BuildTermName(cal);
        }

        var resolvedCalendarId = cal.Id ?? cal.CalendarId
            ?? throw new InvalidOperationException("校历数据缺少学期 ID");
        if (cal.BeginDay is not long beginMs)
            throw new InvalidOperationException("校历数据缺少起始日");
        var year = cal.Year ?? DateTime.Now.Year;
        var firstMonday = TongjiCleaner.FirstMonday(beginMs);
        var (ay, sm) = TongjiCleaner.ParseTermName(displayName);

        // 2) 节假日 → 补全为放假日期集合
        var holidaysRaw = await _schedule.GetHolidaysAsync(client, session, year);
        var holidays = TongjiCleaner.ParseHolidayRanges(holidaysRaw, year);

        // 3) 课表 → 离散展开 → 聚合
        var courses = await _schedule.GetStudentTimetableAsync(client, session, resolvedCalendarId);
        var periods = TongjiPeriodTable.Periods.Select(p => p.No).ToHashSet();
        if (courses.Any(c => string.IsNullOrWhiteSpace(c.CourseCode) || string.IsNullOrWhiteSpace(c.CourseName)
            || c.TimeTableList is not { Count: > 0 } || c.TimeTableList.Any(t =>
                t.DayOfWeek is not (>= 1 and <= 7) || t.TimeStart is not int start ||
                !periods.Contains(start) || !periods.Contains(t.TimeEnd ?? start) ||
                t.Weeks is not { Count: > 0 } || t.Weeks.Any(w => w is < 1 or > 30))))
            throw new InvalidOperationException("教务课表数据不完整，已停止同步");
        var events = TongjiCleaner.ExpandToEvents(courses, firstMonday, holidays);
        if (courses.Any(c => !events.Any(e => e.Code == c.CourseCode?.Trim())))
            throw new InvalidOperationException("有课程未能解析出有效课次，已停止同步");
        var drafts = IcsCourseAggregator.Aggregate(events, ay, sm);

        return new IcsParseResult
        {
            AcademicYear = ay,
            Semester = sm,
            FirstWeekMonday = firstMonday,
            Courses = drafts,
        };
    }

    public async Task<IReadOnlyList<UrpTermOption>> GetTermsAsync(Guid userId, string studentId, string password,
        CancellationToken ct = default)
    {
        var session = await GetOrCreateSessionAsync(userId, studentId, password, ct);
        using var client = CreateClientFor(session);

        // 当前学期（用于标记 IsCurrent），失败不阻断列表返回
        int? currentId = null;
        try
        {
            var cur = await _schedule.GetCurrentTermCalendarAsync(client, session);
            currentId = cur.SchoolCalendar?.Id ?? cur.SchoolCalendar?.CalendarId ?? cur.CalendarId;
        }
        catch { /* 忽略：列表仍可返回，仅不标记当前 */ }

        var list = await _schedule.GetCalendarListAsync(client, session);
        return list
            .Where(c => (c.Id ?? c.CalendarId) is int && c.Year is int)
            .Select(c =>
            {
                var id = (c.Id ?? c.CalendarId)!.Value;
                var y = c.Year!.Value;
                var name = c.Name;
                if (string.IsNullOrWhiteSpace(name))
                    name = c.Term is int t ? $"{y}-{y + 1}学年第{t}学期" : $"学期 {id}";
                return new UrpTermOption(id, name!, y, c.Term ?? 0, id == currentId);
            })
            .ToList();
    }

    private static string BuildTermName(TongjiRawCalendar cal)
        => cal.Term is int t && cal.Year is int y ? $"{y}-{y + 1}学年第{t}学期" : "";

    /// <summary>按学期名匹配：优先校历自带 Name，其次用 year/term 拼出的标准名。大小写不敏感。</summary>
    private static bool MatchesTermName(TongjiRawCalendar cal, string input)
    {
        var target = input.Trim();
        if (target.Length == 0) return false;
        if (!string.IsNullOrWhiteSpace(cal.Name) &&
            cal.Name.Trim().Equals(target, StringComparison.OrdinalIgnoreCase))
            return true;
        return BuildTermName(cal).Equals(target, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpClient CreateClientFor(TongjiSession session)
    {
        var cookies = new CookieContainer();
        cookies.Add(new Uri(TongjiConstants.OneBaseUrl), new Cookie("sessionid", session.SessionId));
        return CreateClient(cookies);
    }

    private async Task<TongjiSession> GetOrCreateSessionAsync(Guid userId, string studentId, string password, CancellationToken ct)
    {
        // 会话按「用户 + 学号」缓存：同一账号连续抓不同学号的课表时，
        // 不能复用上一次登录的会话（否则会把上一个人的课表返回给下一个人）。
        var key = $"tongji:session:{userId}:{studentId.Trim()}";

        if (_cacheSessions && _cache.TryGetValue<TongjiSession>(key, out var cached) && cached is { IsExpired: false })
        {
            var vcookies = new CookieContainer();
            vcookies.Add(new Uri(TongjiConstants.OneBaseUrl), new Cookie("sessionid", cached.SessionId));
            using var vclient = CreateClient(vcookies);
            if (await _schedule.ValidateSessionAsync(vclient, cached))
                return cached;
        }

        // 缓存未命中 / 已过期 / 校验失败 → 用密码重新登录
        var lcookies = new CookieContainer();
        using var lclient = CreateClient(lcookies);
        var session = await _auth.LoginAsync(lclient, lcookies, studentId, password);
        if (_cacheSessions) _cache.Set(key, session, session.ExpiresAt);
        return session;
    }

    private static HttpClient CreateClient(CookieContainer cookies)
    {
        var handler = new SocketsHttpHandler
        {
            CookieContainer = cookies,
            UseCookies = true,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
        };
        return new HttpClient(handler);
    }
}
