using Microsoft.Extensions.Caching.Memory;
using Genie.Api.Common;
using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Ics;
using Genie.Api.Services.Fetch;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

public interface ICourseService
{
    Task<IReadOnlyList<CourseResponse>> GetMineAsync(Guid userId, CancellationToken cancellationToken);
    Task<CourseResponse> CreateAsync(Guid userId, CreateCourseRequest request, CancellationToken cancellationToken);
    Task<bool> EnrollAsync(Guid userId, Guid courseId, CancellationToken cancellationToken);
    Task<bool> IsEnrolledAsync(Guid userId, Guid courseId, CancellationToken cancellationToken);
    Task<CourseResponse?> ConfirmAsync(Guid userId, Guid courseId, CancellationToken cancellationToken);
    Task<IReadOnlyList<CourseScheduleResponse>?> GetScheduleAsync(Guid userId, Guid courseId, CancellationToken cancellationToken);
    Task<IReadOnlyList<CourseScheduleResponse>?> AddSchedulesAsync(Guid userId, Guid courseId, AddSchedulesRequest request,
        CancellationToken cancellationToken);
    Task<CourseScheduleResponse?> UpdateScheduleAsync(Guid userId, Guid courseId, Guid scheduleId,
        WeekScheduleInput input, CancellationToken cancellationToken);
    Task<bool> DeleteScheduleAsync(Guid userId, Guid courseId, Guid scheduleId, CancellationToken cancellationToken);
    Task<CourseResponse?> UpdateAsync(Guid userId, Guid courseId, UpdateCourseRequest request, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid userId, Guid courseId, CancellationToken cancellationToken);
    Task<BatchUnenrollResponse> BatchUnenrollAsync(Guid userId, BatchUnenrollRequest request, CancellationToken cancellationToken);
    Task<IcsImportPreviewResponse> PreviewIcsImportAsync(Guid userId, string icsText, string source,
        string? academicYear, string? semester, DateOnly? firstMonday, CancellationToken cancellationToken);
    Task<ImportPlan> PlanAsync(Guid user, IcsImportConfirmRequest request, CancellationToken ct);
    Task<IcsImportConfirmResponse> ConfirmIcsImportAsync(Guid userId, IcsImportConfirmRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<ImportHistoryItemResponse>> GetImportHistoryAsync(Guid userId, CancellationToken cancellationToken);
    Task<TermCalendarResponse?> GetTermCalendarAsync(Guid userId, string academicYear, string semester,
        CancellationToken cancellationToken);
    Task<IcsImportPreviewResponse> PreviewFromUrpAsync(Guid userId, string studentId, string password,
        int? calendarId, string? termName, CancellationToken cancellationToken);
    Task<IReadOnlyList<UrpTermOption>> GetUrpTermsAsync(Guid userId, string studentId, string password, CancellationToken cancellationToken);

    /// <summary>已废弃：请改用 AddSchedulesAsync / UpdateScheduleAsync / DeleteScheduleAsync。</summary>
    Task<WeekImportResponse?> ImportSchedulesAsync(Guid userId, int week, WeekImportRequest request, CancellationToken cancellationToken);
}

public partial class CourseService : ICourseService
{
    private readonly GenieDbContext _db;
    private readonly IReminderPlanner _reminderPlanner;
    private readonly IIcsParser _icsParser;
    private readonly IScheduleFetcher _scheduleFetcher;

    public CourseService(GenieDbContext db, IReminderPlanner reminderPlanner, IIcsParser icsParser,
        IScheduleFetcher scheduleFetcher, IHttpContextAccessor? http = null, IMemoryCache? cache = null)
    {
        _http = http;
        _cache = cache;
        _db = db;
        _reminderPlanner = reminderPlanner;
        _icsParser = icsParser;
        _scheduleFetcher = scheduleFetcher;
    }

    private readonly IHttpContextAccessor? _http;
    private readonly IMemoryCache? _cache;

    public async Task<IReadOnlyList<CourseResponse>> GetMineAsync(Guid userId, CancellationToken cancellationToken)
    {
        var entries = await _db.Enrollments.AsNoTracking().Include(e => e.CourseOffering).ThenInclude(c => c.CourseBoard)
            .Include(e => e.Schedules)
            .Where(e => e.UserId == userId && e.Status == EnrollmentStatus.Active)
            .OrderBy(e => e.CourseOffering.Name).ToListAsync(cancellationToken);
        var terms = await _db.TermCalendars.AsNoTracking().Where(t => t.UserId == userId).ToListAsync(cancellationToken);
        var todos = await _db.Todos.AsNoTracking().Where(t => t.OwnerUserId == userId && t.LinkedEnrollmentId != null)
            .Select(t => new { t.LinkedEnrollmentId, t.Title }).ToListAsync(cancellationToken);
        return entries.Select(e =>
        {
            var c = e.CourseOffering;
            var term = terms.FirstOrDefault(t => t.AcademicYear == c.AcademicYear &&
                SemesterNormalizer.Same(t.Semester, c.Semester));
            var teachers = IcsCourseAggregator.MergeTeachers(e.Schedules.OrderBy(s => s.StartWeek)
                .ThenBy(s => s.DayOfWeek).ThenBy(s => s.StartPeriod)
                .Select(s => s.Teacher ?? e.TeacherNote ?? c.Teacher));
            return new CourseResponse(c.Id, e.DisplayName ?? c.Name, c.Code, e.TeacherNote ?? c.Teacher,
                c.AcademicYear, c.Semester, e.IsConfirmed ? CourseStatus.Confirmed : CourseStatus.Pending,
                e.IsConfirmed ? c.CourseBoard?.Id ?? Guid.Empty : Guid.Empty, e.Id, e.Revision,
                term?.ScheduleRevision ?? 0, c.Name, c.Teacher,
                todos.Where(t => t.LinkedEnrollmentId == e.Id).Select(t => t.Title).ToArray(), teachers);
        }).ToList();
    }

    private async Task<CourseResponse> Result(Guid user, Guid course, CancellationToken ct)
        => (await GetMineAsync(user, ct)).Single(c => c.Id == course);

    private IQueryable<Enrollment> Mine(Guid user) => _db.Enrollments.Include(e => e.CourseOffering)
        .ThenInclude(c => c.CourseBoard).Include(e => e.Snapshot)
        .Where(e => e.UserId == user && e.Status == EnrollmentStatus.Active);

    private static DomainException Stale() => new("课表或关联待办已变更，请刷新后重试", 409);

    // Read the version before checking conflicts. EF includes both original versions
    // in UPDATE predicates and rolls back the entire SaveChanges on a lost race.
    private async Task<TermCalendar> Term(Guid user, string year, string semester, CancellationToken ct)
    {
        var matching = (await _db.TermCalendars.Where(t => t.UserId == user && t.AcademicYear == year)
            .ToListAsync(ct)).Where(t => SemesterNormalizer.Same(t.Semester, semester)).ToList();
        matching.AddRange(_db.TermCalendars.Local.Where(t => _db.Entry(t).State == EntityState.Added && t.UserId == user &&
            t.AcademicYear == year && SemesterNormalizer.Same(t.Semester, semester)));
        if (matching.Count > 1)
            throw new DomainException("同一学期存在多份校历，请先核对学期起始日期");
        var term = matching.SingleOrDefault();
        return term ?? _db.TermCalendars.Add(new TermCalendar
            { UserId = user, AcademicYear = year, Semester = semester }).Entity;
    }

    private async Task Touch(Enrollment e, CancellationToken ct, bool creating = false)
    {
        var term = await Term(e.UserId, e.CourseOffering.AcademicYear, e.CourseOffering.Semester, ct);
        var request = _http?.HttpContext?.Request;
        if (request != null)
        {
            var suffix = request.Path.Value?.EndsWith("batch-unenroll") == true ? "." + e.CourseOfferingId : "";
            var original = _db.Entry(term).Property(t => t.ScheduleRevision).OriginalValue;
            if (!long.TryParse(request.Query["scheduleRevision" + suffix], out var version) || version != original ||
                (!creating && (!int.TryParse(request.Query["revision" + suffix], out var revision) || revision != e.Revision)))
                throw Stale();
        }
        term.ScheduleRevision++;
        e.Revision++;
    }

    private async Task<Enrollment> Join(Guid user, CourseOffering course, CancellationToken ct)
    {
        var entry = await _db.Enrollments.Include(e => e.Snapshot).SingleOrDefaultAsync(e =>
            e.UserId == user && e.CourseOfferingId == course.Id, ct);
        if (entry == null)
            entry = _db.Enrollments.Add(new Enrollment { UserId = user, CourseOffering = course, IsConfirmed = false }).Entity;
        if (entry.Status != EnrollmentStatus.Active)
        {
            entry.Status = EnrollmentStatus.Active;
            entry.IsConfirmed = false;
            entry.DisplayName = entry.TeacherNote = null;
            entry.Source = EnrollmentSource.Manual;
        }
        return entry;
    }

    private async Task<CourseOffering> Resolve(string? code, string name, string? teacher, string year,
        string semester, CancellationToken ct)
    {
        code = code?.Trim();
        if (string.IsNullOrEmpty(code) || code.Length > 50) throw new DomainException("请填写有效课程号");
        var course = await _db.CourseOfferings.Include(c => c.CourseBoard).Include(c => c.OfficialSlots)
            .SingleOrDefaultAsync(c => c.Code == code, ct);
        if (course == null)
            return _db.CourseOfferings.Add(new CourseOffering { Code = code, Name = name.Trim(),
                Teacher = NormalizeText(teacher), AcademicYear = year, Semester = semester }).Entity;
        if (course.AcademicYear != year || !SemesterNormalizer.Same(course.Semester, semester))
            throw new DomainException($"课程号 {code} 已对应另一学期，请核对课程号");
        course.Semester = semester;
        return course;
    }

    private static void Activate(Enrollment e)
    {
        e.IsConfirmed = true;
        var c = e.CourseOffering;
        c.Status = CourseStatus.Confirmed;
        c.CourseBoard ??= new CourseBoard { Name = c.Name, CourseOffering = c };
    }

    private static CourseSchedule Slot(Enrollment e, WeekScheduleInput s, string? weeks) => new()
    {
        Enrollment = e, DayOfWeek = s.DayOfWeek, StartPeriod = s.StartPeriod, EndPeriod = s.EndPeriod,
        StartWeek = s.StartWeek, EndWeek = s.EndWeek, WeekPattern = s.WeekPattern, CustomWeeks = weeks,
        Classroom = NormalizeText(s.Classroom), Teacher = NormalizeText(s.Teacher)
    };

    public async Task<CourseResponse> CreateAsync(Guid userId, CreateCourseRequest request, CancellationToken cancellationToken)
    {
        if (request.Schedules.Count == 0) throw new DomainException("请至少添加一条排课");
        var normalized = NormalizeScheduleInputs(request.Schedules);
        var course = await Resolve(request.Code, request.Name, request.Teacher, request.AcademicYear.Trim(),
            SemesterNormalizer.Normalize(request.Semester), cancellationToken);
        if (await IsEnrolledAsync(userId, course.Id, cancellationToken)) throw new DomainException("已经选择该课程");
        var entry = await Join(userId, course, cancellationToken);
        await Touch(entry, cancellationToken, true);
        if (request.FirstWeekMonday is { } firstMonday)
        {
            if (firstMonday.DayOfWeek != DayOfWeek.Monday)
                throw new DomainException("第一教学周日期必须是周一");
            var term = await Term(userId, course.AcademicYear, course.Semester, cancellationToken);
            if (term.FirstWeekMonday != default && term.FirstWeekMonday != firstMonday)
                throw new DomainException("该学期已有不同的校历起始日期，请核对后重试");
            term.FirstWeekMonday = firstMonday;
        }
        await EnsureNoConflictsAsync(userId, normalized, null, course, cancellationToken);
        _db.CourseSchedules.AddRange(normalized.Select(n => Slot(entry, n.Input, n.CustomWeeks)));
        await _db.SaveChangesAsync(cancellationToken);
        return await Result(userId, course.Id, cancellationToken);
    }

    public async Task<bool> EnrollAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        var course = await _db.CourseOfferings.Include(c => c.CourseBoard).SingleOrDefaultAsync(c => c.Id == courseId, cancellationToken);
        if (course == null) return false;
        if (await IsEnrolledAsync(userId, courseId, cancellationToken)) return true;
        var entry = await Join(userId, course, cancellationToken);
        await Touch(entry, cancellationToken, true);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public Task<bool> IsEnrolledAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
        => Mine(userId).AnyAsync(e => e.CourseOfferingId == courseId, cancellationToken);

    public async Task<CourseResponse?> ConfirmAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        var entry = await Mine(userId).SingleOrDefaultAsync(e => e.CourseOfferingId == courseId, cancellationToken);
        if (entry == null) return null;
        if (!entry.IsConfirmed)
        {
            await Touch(entry, cancellationToken);
            Activate(entry);
            await _db.SaveChangesAsync(cancellationToken);
            foreach (var todo in await _db.Todos.Where(t => t.CourseOfferingId == courseId &&
                t.Status == TodoStatus.Published).ToListAsync(cancellationToken))
                await _reminderPlanner.RebuildAsync(todo, userId, cancellationToken);
        }
        return await Result(userId, courseId, cancellationToken);
    }

    public async Task<IReadOnlyList<CourseScheduleResponse>?> GetScheduleAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        if (!await IsEnrolledAsync(userId, courseId, cancellationToken))
            return null;

        return await _db.CourseSchedules
            .Where(s => s.Enrollment.CourseOfferingId == courseId && s.Enrollment.UserId == userId)
            .OrderBy(s => s.DayOfWeek)
            .ThenBy(s => s.StartPeriod)
            .ThenBy(s => s.StartWeek)
            .Select(s => new CourseScheduleResponse(
                s.Id, s.DayOfWeek, s.StartPeriod, s.EndPeriod,
                s.StartWeek, s.EndWeek, s.WeekPattern, s.CustomWeeks, s.Classroom, s.Teacher))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 追加排课（全周冲突校验）：一次可提交多条，与本人已有课表或同批录入项有真实时间重叠即拒绝。
    /// 返回 null 表示课程不存在或未选课。
    /// </summary>
    public async Task<IReadOnlyList<CourseScheduleResponse>?> AddSchedulesAsync(
        Guid userId, Guid courseId, AddSchedulesRequest request, CancellationToken cancellationToken)
    {
        var entry = await Mine(userId).SingleOrDefaultAsync(e => e.CourseOfferingId == courseId, cancellationToken);
        if (entry == null)
            return null;

        if (request.Schedules.Count == 0)
            throw new DomainException("没有可录入的排课");

        await Touch(entry, cancellationToken);
        var normalized = NormalizeScheduleInputs(request.Schedules);
        await EnsureNoConflictsAsync(userId, normalized, null, entry.CourseOffering, cancellationToken);

        var entities = normalized.Select(n => Slot(entry, n.Input, n.CustomWeeks)).ToList();
        _db.CourseSchedules.AddRange(entities);
        await _db.SaveChangesAsync(cancellationToken);

        return entities.Select(ToScheduleResponse).ToList();
    }

    /// <summary>
    /// 修改单条排课（整体覆盖该时间槽）。冲突校验排除这条排课自身，改时间不会与自己冲突。
    /// 返回 null 表示未选课、课程不存在或排课不属于该课程。
    /// </summary>
    public async Task<CourseScheduleResponse?> UpdateScheduleAsync(
        Guid userId, Guid courseId, Guid scheduleId, WeekScheduleInput input, CancellationToken cancellationToken)
    {
        var entry = await Mine(userId).SingleOrDefaultAsync(e => e.CourseOfferingId == courseId, cancellationToken);
        if (entry == null)
            return null;

        var schedule = await _db.CourseSchedules
            .FirstOrDefaultAsync(s => s.Id == scheduleId && s.Enrollment.CourseOfferingId == courseId && s.Enrollment.UserId == userId, cancellationToken);
        if (schedule is null)
            return null;

        await Touch(entry, cancellationToken);
        var normalized = NormalizeScheduleInputs(new[] { input });
        await EnsureNoConflictsAsync(userId, normalized, scheduleId, entry.CourseOffering, cancellationToken);

        var (item, customWeeks) = normalized[0];
        await CancelClasses(userId, scheduleId, cancellationToken);
        schedule.DayOfWeek = item.DayOfWeek;
        schedule.StartPeriod = item.StartPeriod;
        schedule.EndPeriod = item.EndPeriod;
        schedule.StartWeek = item.StartWeek;
        schedule.EndWeek = item.EndWeek;
        schedule.WeekPattern = item.WeekPattern;
        schedule.CustomWeeks = customWeeks;
        schedule.Classroom = string.IsNullOrWhiteSpace(item.Classroom) ? null : item.Classroom.Trim();
        schedule.Teacher = NormalizeText(item.Teacher);

        await _db.SaveChangesAsync(cancellationToken);
        return ToScheduleResponse(schedule);
    }

    /// <summary>删除单条排课。返回 false 表示未选课、课程不存在或排课不属于该课程。</summary>
    public async Task<bool> DeleteScheduleAsync(
        Guid userId, Guid courseId, Guid scheduleId, CancellationToken cancellationToken)
    {
        var entry = await Mine(userId).SingleOrDefaultAsync(e => e.CourseOfferingId == courseId, cancellationToken);
        if (entry == null)
            return false;

        var schedule = await _db.CourseSchedules
            .FirstOrDefaultAsync(s => s.Id == scheduleId && s.Enrollment.CourseOfferingId == courseId && s.Enrollment.UserId == userId, cancellationToken);
        if (schedule is null)
            return false;

        await Touch(entry, cancellationToken);
        schedule.IsDeleted = true;
        await CancelClasses(userId, scheduleId, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static CourseScheduleResponse ToScheduleResponse(CourseSchedule schedule)
        => new(schedule.Id, schedule.DayOfWeek, schedule.StartPeriod, schedule.EndPeriod,
            schedule.StartWeek, schedule.EndWeek, schedule.WeekPattern, schedule.CustomWeeks, schedule.Classroom, schedule.Teacher);

    /// <summary>
    /// 编辑本人别名与教师备注，显式 null 清除覆盖。
    /// </summary>
    public async Task<CourseResponse?> UpdateAsync(Guid userId, Guid courseId, UpdateCourseRequest request, CancellationToken cancellationToken)
    {
        var e = await Mine(userId).SingleOrDefaultAsync(x => x.CourseOfferingId == courseId, cancellationToken);
        if (e == null) return null;
        if (request.Name != null || request.Code != null || request.Teacher != null ||
            request.AcademicYear != null || request.Semester != null)
            throw new DomainException("公共课程信息不可修改，请升级客户端");
        await Touch(e, cancellationToken);
        if (request.HasDisplayName) e.DisplayName = NormalizeText(request.DisplayName);
        if (request.HasTeacherNote) e.TeacherNote = NormalizeText(request.TeacherNote);
        await _db.SaveChangesAsync(cancellationToken);
        return await Result(userId, courseId, cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        if (!await UnenrollCoreAsync(userId, courseId, cancellationToken))
            return false;

        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// 批量退课：按课程 Id 逐门执行与单门退课完全相同的清理逻辑，最后一次保存。
    /// 未选修/不存在的课程跳过，重复 Id 自动去重；返回实际退课成功的门数。
    /// </summary>
    public async Task<BatchUnenrollResponse> BatchUnenrollAsync(
        Guid userId, BatchUnenrollRequest request, CancellationToken cancellationToken)
    {
        var distinctIds = request.CourseIds.Distinct().ToList();
        if (distinctIds.Count == 0)
            throw new DomainException("没有可退的课程");

        int deleted = 0;
        foreach (var courseId in distinctIds)
        {
            if (await UnenrollCoreAsync(userId, courseId, cancellationToken))
                deleted++;
        }

        if (deleted > 0)
            await _db.SaveChangesAsync(cancellationToken);

        return new BatchUnenrollResponse(request.CourseIds.Count, distinctIds.Count, deleted);
    }

    /// <summary>
    /// 取消本人该课次的未发送提醒，保留历史。
    /// </summary>
    private async Task CancelClasses(Guid userId, Guid scheduleId, CancellationToken ct)
    {
        var pending = await _db.ClassReminderDeliveries.Where(d => d.UserId == userId &&
            d.ScheduleId == scheduleId && (d.Status == ReminderDeliveryStatus.Pending ||
            d.Status == ReminderDeliveryStatus.Scheduled)).ToListAsync(ct);
        foreach (var d in pending) d.Status = ReminderDeliveryStatus.Cancelled;
    }

    private async Task<bool> UnenrollCoreAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        var entry = await Mine(userId).SingleOrDefaultAsync(e => e.CourseOfferingId == courseId, cancellationToken);
        if (entry == null) return false;
        await Touch(entry, cancellationToken);
        await Archive(entry, cancellationToken);
        return true;
    }

    private async Task Archive(Enrollment entry, CancellationToken ct)
    {
        entry.Status = EnrollmentStatus.Archived;
        entry.IsConfirmed = false;
        if (entry.Snapshot != null) _db.Remove(entry.Snapshot);
        entry.Snapshot = null;
        foreach (var slot in await _db.CourseSchedules.Where(s => s.EnrollmentId == entry.Id).ToListAsync(ct))
        {
            slot.IsDeleted = true;
            await CancelClasses(entry.UserId, slot.Id, ct);
        }
        var todos = await _db.Todos.Where(t => t.CourseOfferingId == entry.CourseOfferingId ||
            (t.Scope == EventScope.Personal && t.OwnerUserId == entry.UserId && t.LinkedEnrollmentId == entry.Id))
            .ToListAsync(ct);
        // Tombstones keep the delivery history readable without exposing deleted tasks.
        foreach (var todo in todos.Where(t => t.Scope == EventScope.Personal &&
            t.OwnerUserId == entry.UserId && t.LinkedEnrollmentId == entry.Id)) todo.IsDeleted = true;
        var ids = todos.Select(t => t.Id).ToArray();
        var pending = await _db.ReminderDeliveries.Where(d => d.UserId == entry.UserId && ids.Contains(d.EventId)
            && (d.Status == ReminderDeliveryStatus.Pending || d.Status == ReminderDeliveryStatus.Scheduled)).ToListAsync(ct);
        foreach (var d in pending) d.Status = ReminderDeliveryStatus.Cancelled;
    }

    public async Task<IcsImportPreviewResponse> PreviewIcsImportAsync(
        Guid userId, string icsText, string source,
        string? academicYear, string? semester, DateOnly? firstMonday, CancellationToken cancellationToken)
    {
        if (!icsText.TrimEnd().EndsWith("END:VCALENDAR", StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(icsText, @"(?im)^RRULE[:;]"))
            throw new DomainException("请提供完整的、已展开为逐次上课事件的学期 ICS 文件");
        var parsed = _icsParser.Parse(icsText, firstMonday);
        if (parsed.FirstWeekMonday is not { DayOfWeek: DayOfWeek.Monday })
            throw new DomainException("请填写第一教学周周一后重新预览");
        if (!string.IsNullOrWhiteSpace(academicYear)) parsed.AcademicYear = academicYear.Trim();
        if (!string.IsNullOrWhiteSpace(semester)) parsed.Semester = semester.Trim();
        // 学期写法归一：ICS 里的「第一学期」与教务抓取的「1」视为同一学期
        parsed.Semester = SemesterNormalizer.Normalize(parsed.Semester);

        return await PreviewAsync(userId, source, parsed.AcademicYear, parsed.Semester,
            parsed.FirstWeekMonday, parsed.Courses, false, cancellationToken);
    }

    /// <summary>
    /// 学号密码一键抓取预览：登录同济教务系统抓课表，清洗为草稿并标注冲突（不入库）。
    /// 确认入库复用 <see cref="ConfirmIcsImportAsync"/>（request.Source = "urp"）。
    /// </summary>
    public async Task<IcsImportPreviewResponse> PreviewFromUrpAsync(
        Guid userId, string studentId, string password, int? calendarId, string? termName, CancellationToken cancellationToken)
    {
        var parsed = await _scheduleFetcher.FetchAsync(userId, studentId, password, calendarId, termName, cancellationToken);
        return await PreviewAsync(userId, "urp", parsed.AcademicYear, parsed.Semester,
            parsed.FirstWeekMonday, parsed.Courses, true, cancellationToken);
    }

    /// <summary>拉取可选学期列表（供前端下拉选择），密码仅内存使用。</summary>
    public async Task<IReadOnlyList<UrpTermOption>> GetUrpTermsAsync(
        Guid userId, string studentId, string password, CancellationToken cancellationToken)
        => await _scheduleFetcher.GetTermsAsync(userId, studentId, password, cancellationToken);

    /// <summary>
    /// 手动按周录入排课：给已有课程追加一条或多条排课（支持周次区间 / 单双周 / 自定义周）。
    /// 保留旧参数，全部生效教学周均检查冲突。
    /// 仅已选课成员可操作；返回 null 表示课程不存在或未选课。
    /// </summary>
    public async Task<WeekImportResponse?> ImportSchedulesAsync(
        Guid userId, int week, WeekImportRequest request, CancellationToken cancellationToken)
    {
        if (week < 1 || week > 30) throw new DomainException("基准教学周必须在 1-30 之间");
        var rows = await AddSchedulesAsync(userId, request.CourseId,
            new AddSchedulesRequest { Schedules = request.Schedules }, cancellationToken);
        return rows == null ? null : new WeekImportResponse(week, request.CourseId, rows.Count, rows);
    }

    private static List<(WeekScheduleInput Input, string? CustomWeeks)> NormalizeScheduleInputs(
        IReadOnlyList<WeekScheduleInput> schedules)
    {
        var normalized = new List<(WeekScheduleInput Input, string? CustomWeeks)>();
        for (int i = 0; i < schedules.Count; i++)
        {
            var s = schedules[i];
            string label = $"第 {i + 1} 条排课";
            if (s.DayOfWeek < 1 || s.DayOfWeek > 7)
                throw new DomainException($"{label}：星期必须在 1-7 之间");
            if (s.StartPeriod < 1 || s.StartPeriod > 20 || s.EndPeriod < 1 || s.EndPeriod > 20
                || s.StartPeriod > s.EndPeriod)
                throw new DomainException($"{label}：节次必须在 1-20 之间且起止节合法");
            if (s.StartWeek < 1 || s.StartWeek > 30 || s.EndWeek < 1 || s.EndWeek > 30
                || s.StartWeek > s.EndWeek)
                throw new DomainException($"{label}：周次必须在 1-30 之间且起止周合法");
            if (!Enum.IsDefined(typeof(WeekPattern), s.WeekPattern))
                throw new DomainException($"{label}：周次模式不合法");

            string? customWeeks = null;
            if (s.WeekPattern == WeekPattern.Custom)
            {
                var weeks = ParseCustomWeeks(s.CustomWeeks);
                if (weeks.Count == 0)
                    throw new DomainException($"{label}：自定义周模式下必须填写自定义周次（如 1,3,5）");
                if (weeks.Any(w => w < s.StartWeek || w > s.EndWeek))
                    throw new DomainException($"{label}：自定义周次必须落在第 {s.StartWeek}-{s.EndWeek} 周区间内");
                customWeeks = string.Join(",", weeks);
            }
            normalized.Add((s, customWeeks));
        }
        return normalized;
    }

    /// <summary>
    /// 全周冲突校验：与本人已有课表、以及本批录入项之间，只要存在共同生效的教学周
    /// 且星期相同、节次重叠就抛 <see cref="DomainException"/>。
    /// 相比按某一基准周校验，单双周/自定义周不会误报，也不需要用户填无关参数。
    /// <paramref name="excludeScheduleId"/> 用于「修改某条排课」时排除它自身。
    /// </summary>
    private async Task EnsureNoConflictsAsync(Guid userId,
        IReadOnlyList<(WeekScheduleInput Input, string? CustomWeeks)> normalized,
        Guid? excludeScheduleId, CourseOffering course,
        CancellationToken cancellationToken, Guid[]? replacing = null)
    {
        var scheduleQuery = _db.Enrollments
            .Where(e => e.UserId == userId && e.Status == EnrollmentStatus.Active)
            .Where(e => e.CourseOffering.AcademicYear == course.AcademicYear)
            .SelectMany(e => e.Schedules);
        if (replacing != null) scheduleQuery = scheduleQuery.Where(s => !replacing.Contains(s.EnrollmentId));
        if (excludeScheduleId is Guid excluded)
            scheduleQuery = scheduleQuery.Where(s => s.Id != excluded);

        var mySchedules = await scheduleQuery
            .Select(s => new
            {
                s.Enrollment.CourseOffering.Name,
                s.Enrollment.CourseOffering.Semester,
                s.DayOfWeek,
                s.StartPeriod,
                s.EndPeriod,
                s.StartWeek,
                s.EndWeek,
                s.WeekPattern,
                s.CustomWeeks
            })
            .ToListAsync(cancellationToken);

        var conflicts = new List<string>();
        for (int i = 0; i < normalized.Count; i++)
        {
            var s = normalized[i].Input;

            foreach (var existing in mySchedules.Where(item => SemesterNormalizer.Same(item.Semester, course.Semester)))
            {
                if (existing.DayOfWeek == s.DayOfWeek
                    && PeriodsOverlap(existing.StartPeriod, existing.EndPeriod, s.StartPeriod, s.EndPeriod)
                    && WeeksOverlap(existing.StartWeek, existing.EndWeek, existing.WeekPattern, existing.CustomWeeks,
                        s.StartWeek, s.EndWeek, s.WeekPattern, normalized[i].CustomWeeks))
                {
                    conflicts.Add(
                        $"与「{existing.Name}」周{ToChineseWeekday(s.DayOfWeek)} " +
                        $"{s.StartPeriod}-{s.EndPeriod} 节上课时间重叠");
                }
            }

            // 同批录入项之间也互相校验
            for (int j = 0; j < i; j++)
            {
                var previous = normalized[j].Input;
                if (previous.DayOfWeek == s.DayOfWeek
                    && PeriodsOverlap(previous.StartPeriod, previous.EndPeriod, s.StartPeriod, s.EndPeriod)
                    && WeeksOverlap(previous.StartWeek, previous.EndWeek, previous.WeekPattern, normalized[j].CustomWeeks,
                        s.StartWeek, s.EndWeek, s.WeekPattern, normalized[i].CustomWeeks))
                {
                    conflicts.Add(
                        $"同批第 {j + 1} 条与第 {i + 1} 条排课在周{ToChineseWeekday(s.DayOfWeek)} " +
                        $"{s.StartPeriod}-{s.EndPeriod} 节时间重叠");
                }
            }
        }

        if (conflicts.Count > 0)
            throw new DomainException("检测到课表冲突：" + string.Join("；", conflicts));
    }

    /// <summary>两份排课是否存在共同生效的教学周（区间、单双周、自定义周的真实交集）。</summary>
    private static bool WeeksOverlap(int startA, int endA, WeekPattern patternA, string? customA,
        int startB, int endB, WeekPattern patternB, string? customB)
    {
        int from = Math.Max(1, Math.Max(startA, startB));
        int to = Math.Min(60, Math.Min(endA, endB));
        for (int week = from; week <= to; week++)
        {
            if (IsActiveInWeek(startA, endA, patternA, customA, week)
                && IsActiveInWeek(startB, endB, patternB, customB, week))
                return true;
        }
        return false;
    }

    public async Task<IReadOnlyList<ImportHistoryItemResponse>> GetImportHistoryAsync(
        Guid userId, CancellationToken cancellationToken)
    {
        return await _db.ImportHistories
            .AsNoTracking()
            .Where(h => h.UserId == userId)
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new ImportHistoryItemResponse(
                h.Id, h.Source, h.Status, h.Detail, h.ImportedCount, h.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 查询某学期的教学周锚点（第一教学周周一）。课表只存「周几 + 第几周」，
    /// 任何要把课次换算成具体日期的功能（首页今日课程、课前提醒）都需要它。
    /// 返回 null 表示该学期还没有导入过带日期的课表。
    /// </summary>
    public async Task<TermCalendarResponse?> GetTermCalendarAsync(Guid userId, string academicYear,
        string semester, CancellationToken cancellationToken)
    {
        var year = academicYear.Trim();
        var term = SemesterNormalizer.Normalize(semester);
        var matching = (await _db.TermCalendars.AsNoTracking()
            .Where(item => item.UserId == userId && item.AcademicYear == year)
            .ToListAsync(cancellationToken))
            .Where(item => SemesterNormalizer.Same(item.Semester, term)).ToList();
        var calendar = matching.Select(item => item.FirstWeekMonday).Distinct().Count() == 1
            ? matching.First() : null;

        return calendar is null || calendar.FirstWeekMonday == default
            ? null
            : new TermCalendarResponse(calendar.AcademicYear, calendar.Semester, calendar.FirstWeekMonday);
    }

    internal static bool IsActiveInWeek(CourseSchedule schedule, int week) =>
        IsActiveInWeek(schedule.StartWeek, schedule.EndWeek, schedule.WeekPattern, schedule.CustomWeeks, week);

    /// <summary>某条排课在指定教学周是否生效（与前端 weeks.ts 的判定保持一致）。</summary>
    internal static bool IsActiveInWeek(int startWeek, int endWeek, WeekPattern pattern, string? customWeeks, int week)
    {
        if (week < startWeek || week > endWeek) return false;
        switch (pattern)
        {
            case WeekPattern.Every: return true;
            case WeekPattern.Odd: return week % 2 == 1;
            case WeekPattern.Even: return week % 2 == 0;
            case WeekPattern.Custom: return ParseCustomWeeks(customWeeks).Contains(week);
            default: return false;
        }
    }

    /// <summary>空白字符串统一为 null，用于课程身份的严格全等比较（null 只匹配 null）。</summary>
    private static string? NormalizeText(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>排课时间槽签名：周几+节次+周次+周模式+自定义周次+教室，用于导入时去重。</summary>
    private static string ScheduleSignature(CourseSchedule schedule)
        => string.Join('|', schedule.DayOfWeek, schedule.StartPeriod, schedule.EndPeriod,
            schedule.StartWeek, schedule.EndWeek, (int)schedule.WeekPattern,
            schedule.CustomWeeks ?? string.Empty, schedule.Classroom ?? string.Empty);

    /// <summary>解析逗号/中文逗号/空白分隔的自定义周次，去重排序，忽略非法值（1-60）。</summary>
    internal static List<int> ParseCustomWeeks(string? value)
    {
        var weeks = new HashSet<int>();
        if (!string.IsNullOrWhiteSpace(value))
        {
            foreach (var part in value.Split(
                new[] { ',', '，', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part, out var w) && w >= 1 && w <= 60)
                    weeks.Add(w);
            }
        }
        return weeks.OrderBy(w => w).ToList();
    }

    private static bool PeriodsOverlap(int aStart, int aEnd, int bStart, int bEnd)
        => aStart <= bEnd && bStart <= aEnd;

    private static string ToChineseWeekday(int dayOfWeek) => dayOfWeek switch
    {
        1 => "一", 2 => "二", 3 => "三", 4 => "四", 5 => "五", 6 => "六", 7 => "日",
        _ => "?"
    };
}
