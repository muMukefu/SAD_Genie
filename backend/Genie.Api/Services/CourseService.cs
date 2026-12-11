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
    Task<CourseResponse?> UpdateAsync(Guid userId, Guid courseId, UpdateCourseRequest request, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid userId, Guid courseId, CancellationToken cancellationToken);
    Task<IcsImportPreviewResponse> PreviewIcsImportAsync(Guid userId, string icsText, string source,
        string? academicYear, string? semester, DateOnly? firstMonday, CancellationToken cancellationToken);
    Task<IcsImportConfirmResponse> ConfirmIcsImportAsync(Guid userId, IcsImportConfirmRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<ImportHistoryItemResponse>> GetImportHistoryAsync(Guid userId, CancellationToken cancellationToken);
    Task<IcsImportPreviewResponse> PreviewFromUrpAsync(Guid userId, string studentId, string password,
        int? calendarId, string? termName, CancellationToken cancellationToken);
    Task<IReadOnlyList<UrpTermOption>> GetUrpTermsAsync(Guid userId, string studentId, string password, CancellationToken cancellationToken);
    Task<WeekImportResponse?> ImportSchedulesAsync(Guid userId, int week, WeekImportRequest request, CancellationToken cancellationToken);
}

public class CourseService : ICourseService
{
    private readonly GenieDbContext _db;
    private readonly IReminderPlanner _reminderPlanner;
    private readonly IIcsParser _icsParser;
    private readonly IScheduleFetcher _scheduleFetcher;

    public CourseService(GenieDbContext db, IReminderPlanner reminderPlanner, IIcsParser icsParser,
        IScheduleFetcher scheduleFetcher)
    {
        _db = db;
        _reminderPlanner = reminderPlanner;
        _icsParser = icsParser;
        _scheduleFetcher = scheduleFetcher;
    }

    public async Task<IReadOnlyList<CourseResponse>> GetMineAsync(Guid userId, CancellationToken cancellationToken)
    {
        return await _db.Enrollments
            .AsNoTracking()
            .Where(enrollment => enrollment.UserId == userId && enrollment.Status == EnrollmentStatus.Active)
            .OrderBy(enrollment => enrollment.CourseOffering.Name)
            .Select(enrollment => new CourseResponse(
                enrollment.CourseOffering.Id,
                enrollment.CourseOffering.Name,
                enrollment.CourseOffering.Code,
                enrollment.CourseOffering.Teacher,
                enrollment.CourseOffering.AcademicYear,
                enrollment.CourseOffering.Semester,
                enrollment.CourseOffering.Status,
                enrollment.CourseOffering.CourseBoard != null
                    ? enrollment.CourseOffering.CourseBoard.Id
                    : Guid.Empty))
            .ToListAsync(cancellationToken);
    }

    public async Task<CourseResponse> CreateAsync(Guid userId, CreateCourseRequest request, CancellationToken cancellationToken)
    {
        var course = new CourseOffering
        {
            Name = request.Name.Trim(),
            Code = request.Code?.Trim(),
            Teacher = request.Teacher?.Trim(),
            AcademicYear = request.AcademicYear.Trim(),
            Semester = request.Semester.Trim(),
            Status = CourseStatus.Pending   // BR1：待确认，不生成板块、不触发提醒
        };
        var enrollment = new Enrollment
        {
            UserId = userId,
            CourseOffering = course,
            Status = EnrollmentStatus.Active,
            Source = EnrollmentSource.Manual
        };

        _db.AddRange(course, enrollment);
        await _db.SaveChangesAsync(cancellationToken);

        // Pending 阶段尚无板块，BoardId 返回空；确认后由 ConfirmAsync 生成。
        return new CourseResponse(course.Id, course.Name, course.Code, course.Teacher,
            course.AcademicYear, course.Semester, course.Status, Guid.Empty);
    }

    public async Task<bool> EnrollAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        if (!await _db.CourseOfferings.AnyAsync(course => course.Id == courseId, cancellationToken))
            return false;

        var enrollment = await _db.Enrollments
            .SingleOrDefaultAsync(item => item.UserId == userId && item.CourseOfferingId == courseId, cancellationToken);

        if (enrollment is null)
        {
            _db.Enrollments.Add(new Enrollment
            {
                UserId = userId,
                CourseOfferingId = courseId,
                Status = EnrollmentStatus.Active,
                Source = EnrollmentSource.Manual
            });
        }
        else
        {
            enrollment.Status = EnrollmentStatus.Active;
        }

        await _db.SaveChangesAsync(cancellationToken);

        // 加入课程后，为课程中已有的生效事件生成提醒计划（考试/作业/调课属于全体选课成员）。
        var existingEvents = await _db.Todos
            .Where(campusEvent => campusEvent.CourseOfferingId == courseId
                && campusEvent.Status == TodoStatus.Published)
            .ToListAsync(cancellationToken);
        foreach (var campusEvent in existingEvents)
            await _reminderPlanner.RebuildAsync(campusEvent, userId, cancellationToken);

        return true;
    }

    public async Task<bool> IsEnrolledAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        return await _db.Enrollments.AnyAsync(enrollment => enrollment.UserId == userId
            && enrollment.CourseOfferingId == courseId
            && enrollment.Status == EnrollmentStatus.Active, cancellationToken);
    }

    /// <summary>
    /// 确认课程（BR1）：Pending → Confirmed，生成课程板块并为全体选课学生重建提醒。
    /// 仅已选课成员可操作；已确认时幂等返回。
    /// </summary>
    public async Task<CourseResponse?> ConfirmAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        if (!await IsEnrolledAsync(userId, courseId, cancellationToken))
            return null;

        var course = await _db.CourseOfferings.FindAsync(new object[] { courseId }, cancellationToken);
        if (course is null)
            return null;

        if (course.Status == CourseStatus.Confirmed)
        {
            var existingBoard = await _db.CourseBoards
                .AsNoTracking()
                .FirstOrDefaultAsync(b => b.CourseOfferingId == courseId, cancellationToken);
            return new CourseResponse(course.Id, course.Name, course.Code, course.Teacher,
                course.AcademicYear, course.Semester, course.Status, existingBoard?.Id ?? Guid.Empty);
        }

        course.Status = CourseStatus.Confirmed;
        course.UpdatedAt = DateTimeOffset.UtcNow;

        var board = await _db.CourseBoards.FirstOrDefaultAsync(b => b.CourseOfferingId == courseId, cancellationToken);
        if (board is null)
        {
            board = new CourseBoard { Name = course.Name, CourseOfferingId = course.Id };
            _db.CourseBoards.Add(board);
        }

        await _db.SaveChangesAsync(cancellationToken);

        // 为课程已有的生效待办，向全体选课学生补发提醒计划
        var enrolledUserIds = await _db.Enrollments
            .Where(e => e.CourseOfferingId == courseId && e.Status == EnrollmentStatus.Active)
            .Select(e => e.UserId)
            .ToListAsync(cancellationToken);

        var publishedTodos = await _db.Todos
            .Where(t => t.CourseOfferingId == courseId && t.Status == TodoStatus.Published)
            .ToListAsync(cancellationToken);

        foreach (var todo in publishedTodos)
            foreach (var enrolledUserId in enrolledUserIds)
                await _reminderPlanner.RebuildAsync(todo, enrolledUserId, cancellationToken);

        return new CourseResponse(course.Id, course.Name, course.Code, course.Teacher,
            course.AcademicYear, course.Semester, course.Status, board.Id);
    }

    /// <summary>
    /// 获取课程排课（课表网格数据）。仅已选课成员可见。
    /// 返回 null 表示未选课或课程不存在；空列表表示课程存在但暂无排课。
    /// </summary>
    public async Task<IReadOnlyList<CourseScheduleResponse>?> GetScheduleAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        if (!await IsEnrolledAsync(userId, courseId, cancellationToken))
            return null;

        return await _db.CourseSchedules
            .Where(s => s.CourseOfferingId == courseId)
            .OrderBy(s => s.DayOfWeek)
            .ThenBy(s => s.StartPeriod)
            .Select(s => new CourseScheduleResponse(
                s.Id, s.DayOfWeek, s.StartPeriod, s.EndPeriod,
                s.StartWeek, s.EndWeek, s.WeekPattern, s.CustomWeeks, s.Classroom))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 更新课程（部分更新）：仅已选课成员可操作；null/空白字段不修改。
    /// 课程名变更时同步板块名。
    /// </summary>
    public async Task<CourseResponse?> UpdateAsync(Guid userId, Guid courseId, UpdateCourseRequest request, CancellationToken cancellationToken)
    {
        if (!await IsEnrolledAsync(userId, courseId, cancellationToken))
            return null;

        var course = await _db.CourseOfferings.FindAsync(new object[] { courseId }, cancellationToken);
        if (course is null)
            return null;

        if (!string.IsNullOrWhiteSpace(request.Name))
            course.Name = request.Name.Trim();
        if (request.Code is not null)
            course.Code = string.IsNullOrWhiteSpace(request.Code) ? null : request.Code.Trim();
        if (request.Teacher is not null)
            course.Teacher = string.IsNullOrWhiteSpace(request.Teacher) ? null : request.Teacher.Trim();
        if (!string.IsNullOrWhiteSpace(request.AcademicYear))
            course.AcademicYear = request.AcademicYear.Trim();
        if (!string.IsNullOrWhiteSpace(request.Semester))
            course.Semester = request.Semester.Trim();

        course.UpdatedAt = DateTimeOffset.UtcNow;

        // 课程名变更时同步板块名（跟踪查询，可直接修改）
        var board = await _db.CourseBoards
            .FirstOrDefaultAsync(b => b.CourseOfferingId == courseId, cancellationToken);
        if (board is not null && board.Name != course.Name)
            board.Name = course.Name;

        await _db.SaveChangesAsync(cancellationToken);

        return new CourseResponse(course.Id, course.Name, course.Code, course.Teacher,
            course.AcademicYear, course.Semester, course.Status, board?.Id ?? Guid.Empty);
    }

    /// <summary>
    /// 删除/退课（方案 B）：
    /// - 当前用户退课（删除选课记录，并取消该用户对本课程的待发送提醒）；
    /// - 若退课后无人选课，级联清理课程本体、板块（含帖子/评论）、排课、待办与提醒。
    /// 返回 false 表示未选课或课程不存在。
    /// </summary>
    public async Task<bool> DeleteAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
    {
        var enrollment = await _db.Enrollments
            .FirstOrDefaultAsync(e => e.UserId == userId
                && e.CourseOfferingId == courseId
                && e.Status == EnrollmentStatus.Active, cancellationToken);
        if (enrollment is null)
            return false;

        // 收集该课程所有待办 Id，用于取消当前用户的待发送提醒
        var courseTodoIds = await _db.Todos
            .Where(t => t.CourseOfferingId == courseId)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        if (courseTodoIds.Count > 0)
        {
            var myPendingDeliveries = await _db.ReminderDeliveries
                .Where(d => d.UserId == userId
                    && courseTodoIds.Contains(d.EventId)
                    && (d.Status == ReminderDeliveryStatus.Pending
                        || d.Status == ReminderDeliveryStatus.Scheduled))
                .ToListAsync(cancellationToken);
            myPendingDeliveries.ForEach(d => d.Status = ReminderDeliveryStatus.Cancelled);
        }

        // 退课
        _db.Enrollments.Remove(enrollment);

        // 退课后若无人选课，清理课程本体（板块/帖子/评论/排课由 EF 级联删除；待办需手动删）
        var remainingCount = await _db.Enrollments
            .CountAsync(e => e.CourseOfferingId == courseId
                && e.Status == EnrollmentStatus.Active
                && e.UserId != userId, cancellationToken);

        if (remainingCount == 0)
        {
            var todosToDelete = await _db.Todos
                .Where(t => t.CourseOfferingId == courseId)
                .ToListAsync(cancellationToken);
            if (todosToDelete.Count > 0)
                _db.Todos.RemoveRange(todosToDelete);

            var course = await _db.CourseOfferings.FindAsync(new object[] { courseId }, cancellationToken);
            if (course is not null)
                _db.CourseOfferings.Remove(course);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// ICS 导入预览：解析 .ics 为课程草稿（不入库），并标注与用户已有课表的冲突。
    /// </summary>
    public async Task<IcsImportPreviewResponse> PreviewIcsImportAsync(
        Guid userId, string icsText, string source,
        string? academicYear, string? semester, DateOnly? firstMonday, CancellationToken cancellationToken)
    {
        var parsed = _icsParser.Parse(icsText, firstMonday);
        if (!string.IsNullOrWhiteSpace(academicYear)) parsed.AcademicYear = academicYear.Trim();
        if (!string.IsNullOrWhiteSpace(semester)) parsed.Semester = semester.Trim();

        var (courses, totalConflicts) = await AnnotateConflictsAsync(userId, parsed.Courses, cancellationToken);

        return new IcsImportPreviewResponse(
            source, parsed.AcademicYear, parsed.Semester,
            parsed.FirstWeekMonday, courses, totalConflicts);
    }

    /// <summary>
    /// 学号密码一键抓取预览：登录同济教务系统抓课表，清洗为草稿并标注冲突（不入库）。
    /// 确认入库复用 <see cref="ConfirmIcsImportAsync"/>（request.Source = "urp"）。
    /// </summary>
    public async Task<IcsImportPreviewResponse> PreviewFromUrpAsync(
        Guid userId, string studentId, string password, int? calendarId, string? termName, CancellationToken cancellationToken)
    {
        var parsed = await _scheduleFetcher.FetchAsync(userId, studentId, password, calendarId, termName, cancellationToken);
        var (courses, totalConflicts) = await AnnotateConflictsAsync(userId, parsed.Courses, cancellationToken);
        return new IcsImportPreviewResponse(
            "urp", parsed.AcademicYear, parsed.Semester,
            parsed.FirstWeekMonday, courses, totalConflicts);
    }

    /// <summary>拉取可选学期列表（供前端下拉选择），密码仅内存使用。</summary>
    public async Task<IReadOnlyList<UrpTermOption>> GetUrpTermsAsync(
        Guid userId, string studentId, string password, CancellationToken cancellationToken)
        => await _scheduleFetcher.GetTermsAsync(userId, studentId, password, cancellationToken);

    /// <summary>
    /// 手动按周录入排课：给已有课程追加一条或多条排课（支持周次区间 / 单双周 / 自定义周）。
    /// <paramref name="week"/> 是当前查看的教学周，仅用作冲突校验基准——在该周与用户已有课表
    /// （含同批录入项）时段重叠将抛 <see cref="DomainException"/> 拒绝。
    /// 仅已选课成员可操作；返回 null 表示课程不存在或未选课。
    /// </summary>
    public async Task<WeekImportResponse?> ImportSchedulesAsync(
        Guid userId, int week, WeekImportRequest request, CancellationToken cancellationToken)
    {
        if (week < 1 || week > 30)
            throw new DomainException($"基准教学周必须在 1-30 之间，当前为 {week}");
        if (request.Schedules.Count == 0)
            throw new DomainException("没有可录入的排课");

        if (!await IsEnrolledAsync(userId, request.CourseId, cancellationToken))
            return null;

        var course = await _db.CourseOfferings.FindAsync(new object[] { request.CourseId }, cancellationToken);
        if (course is null)
            return null;

        // 逐条校验并规范化（自定义周次去重、排序、限定区间内）
        var normalized = new List<(WeekScheduleInput Input, string? CustomWeeks)>();
        for (int i = 0; i < request.Schedules.Count; i++)
        {
            var s = request.Schedules[i];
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

        // 取用户所有已选课程的排课，用于冲突检测
        var mySchedules = await _db.Enrollments
            .Where(e => e.UserId == userId && e.Status == EnrollmentStatus.Active)
            .SelectMany(e => e.CourseOffering.Schedules)
            .Select(s => new
            {
                s.CourseOffering.Name,
                s.DayOfWeek,
                s.StartPeriod,
                s.EndPeriod,
                s.StartWeek,
                s.EndWeek,
                s.WeekPattern,
                s.CustomWeeks
            })
            .ToListAsync(cancellationToken);

        var existingActive = mySchedules
            .Where(e => IsActiveInWeek(e.StartWeek, e.EndWeek, e.WeekPattern, e.CustomWeeks, week))
            .ToList();

        var conflicts = new List<string>();
        for (int i = 0; i < normalized.Count; i++)
        {
            var s = normalized[i].Input;
            var active = IsActiveInWeek(s.StartWeek, s.EndWeek, s.WeekPattern, normalized[i].CustomWeeks, week);
            if (!active)
                continue;

            foreach (var ex in existingActive)
            {
                if (ex.DayOfWeek == s.DayOfWeek
                    && PeriodsOverlap(ex.StartPeriod, ex.EndPeriod, s.StartPeriod, s.EndPeriod))
                {
                    conflicts.Add(
                        $"与「{ex.Name}」周{ToChineseWeekday(s.DayOfWeek)} " +
                        $"{s.StartPeriod}-{s.EndPeriod} 节在第 {week} 周时间重叠");
                }
            }

            // 同批录入项之间也互相校验
            for (int j = 0; j < i; j++)
            {
                var p = normalized[j].Input;
                if (IsActiveInWeek(p.StartWeek, p.EndWeek, p.WeekPattern, normalized[j].CustomWeeks, week)
                    && p.DayOfWeek == s.DayOfWeek
                    && PeriodsOverlap(p.StartPeriod, p.EndPeriod, s.StartPeriod, s.EndPeriod))
                {
                    conflicts.Add(
                        $"同批录入的第 {j + 1} 条与第 {i + 1} 条在周{ToChineseWeekday(s.DayOfWeek)} " +
                        $"{s.StartPeriod}-{s.EndPeriod} 节第 {week} 周时间重叠");
                }
            }
        }

        if (conflicts.Count > 0)
            throw new DomainException("检测到课表冲突：" + string.Join("；", conflicts));

        var entities = new List<CourseSchedule>();
        foreach (var (s, customWeeks) in normalized)
        {
            var entity = new CourseSchedule
            {
                CourseOfferingId = course.Id,
                DayOfWeek = s.DayOfWeek,
                StartPeriod = s.StartPeriod,
                EndPeriod = s.EndPeriod,
                StartWeek = s.StartWeek,
                EndWeek = s.EndWeek,
                WeekPattern = s.WeekPattern,
                CustomWeeks = customWeeks,
                Classroom = string.IsNullOrWhiteSpace(s.Classroom) ? null : s.Classroom.Trim()
            };
            _db.CourseSchedules.Add(entity);
            entities.Add(entity);
        }

        await _db.SaveChangesAsync(cancellationToken);

        var responses = entities.Select(e => new CourseScheduleResponse(
            e.Id, e.DayOfWeek, e.StartPeriod, e.EndPeriod,
            e.StartWeek, e.EndWeek, e.WeekPattern, e.CustomWeeks, e.Classroom)).ToList();

        return new WeekImportResponse(week, course.Id, responses.Count, responses);
    }

    /// <summary>标注草稿与用户已有课表的冲突（同周几且节次区间重叠）。</summary>
    private async Task<(List<IcsCourseDraft> Courses, int TotalConflicts)> AnnotateConflictsAsync(
        Guid userId, List<IcsCourseDraft> courses, CancellationToken cancellationToken)
    {
        var mySchedules = await _db.Enrollments
            .Where(e => e.UserId == userId && e.Status == EnrollmentStatus.Active)
            .SelectMany(e => e.CourseOffering.Schedules)
            .Select(s => new { s.CourseOffering.Name, s.DayOfWeek, s.StartPeriod, s.EndPeriod })
            .ToListAsync(cancellationToken);

        int totalConflicts = 0;
        var annotated = courses.Select(course =>
        {
            var conflicts = new List<string>();
            foreach (var sched in course.Schedules)
            {
                foreach (var existing in mySchedules)
                {
                    if (existing.DayOfWeek == sched.DayOfWeek
                        && PeriodsOverlap(existing.StartPeriod, existing.EndPeriod, sched.StartPeriod, sched.EndPeriod))
                    {
                        conflicts.Add(
                            $"与「{existing.Name}」周{ToChineseWeekday(sched.DayOfWeek)} " +
                            $"{sched.StartPeriod}-{sched.EndPeriod} 节时间重叠");
                    }
                }
            }
            totalConflicts += conflicts.Count;
            return course with { Conflicts = conflicts };
        }).ToList();
        return (annotated, totalConflicts);
    }

    /// <summary>
    /// 确认导入：把（可能编辑过的）课程草稿写入 DB。
    /// - 同名（名称+学年+学期）课程已存在 → 仅加选课，不重复建课；
    /// - 否则新建 CourseOffering（导入即 Confirmed，生成板块）+ CourseSchedule + Enrollment；
    /// - 写 ImportHistory 留痕（BR11）。
    /// </summary>
    public async Task<IcsImportConfirmResponse> ConfirmIcsImportAsync(
        Guid userId, IcsImportConfirmRequest request, CancellationToken cancellationToken)
    {
        var responses = new List<CourseResponse>();
        int imported = 0;
        var enrollmentSource = request.Source == "urp" ? EnrollmentSource.Urp : EnrollmentSource.ICS;

        foreach (var draft in request.Courses)
        {
            var existing = await _db.CourseOfferings.FirstOrDefaultAsync(c =>
                c.Name == draft.Name
                && c.AcademicYear == draft.AcademicYear
                && c.Semester == draft.Semester, cancellationToken);

            CourseOffering course;
            if (existing is not null)
            {
                course = existing;
                var alreadyEnrolled = await _db.Enrollments.AnyAsync(e => e.UserId == userId
                    && e.CourseOfferingId == course.Id
                    && e.Status == EnrollmentStatus.Active, cancellationToken);
                if (!alreadyEnrolled)
                {
                    _db.Enrollments.Add(new Enrollment
                    {
                        UserId = userId,
                        CourseOfferingId = course.Id,
                        Status = EnrollmentStatus.Active,
                        Source = enrollmentSource
                    });
                }
            }
            else
            {
                course = new CourseOffering
                {
                    Name = draft.Name.Trim(),
                    Code = string.IsNullOrWhiteSpace(draft.Code) ? null : draft.Code.Trim(),
                    Teacher = string.IsNullOrWhiteSpace(draft.Teacher) ? null : draft.Teacher.Trim(),
                    AcademicYear = draft.AcademicYear,
                    Semester = draft.Semester,
                    Status = CourseStatus.Confirmed   // 用户已在预览核对，导入即确认
                };
                _db.CourseOfferings.Add(course);
                _db.CourseBoards.Add(new CourseBoard { Name = course.Name, CourseOffering = course });
                _db.Enrollments.Add(new Enrollment
                {
                    UserId = userId,
                    CourseOffering = course,
                    Status = EnrollmentStatus.Active,
                    Source = enrollmentSource
                });
                foreach (var s in draft.Schedules)
                {
                    _db.CourseSchedules.Add(new CourseSchedule
                    {
                        CourseOffering = course,
                        DayOfWeek = s.DayOfWeek,
                        StartPeriod = s.StartPeriod,
                        EndPeriod = s.EndPeriod,
                        StartWeek = s.StartWeek,
                        EndWeek = s.EndWeek,
                        WeekPattern = s.WeekPattern,
                        CustomWeeks = s.CustomWeeks,
                        Classroom = s.Classroom
                    });
                }
            }

            imported++;
            responses.Add(new CourseResponse(course.Id, course.Name, course.Code, course.Teacher,
                course.AcademicYear, course.Semester, course.Status, Guid.Empty));
        }

        if (imported > 0)
            await _db.SaveChangesAsync(cancellationToken);

        // 回填新建课程的 BoardId（SaveChanges 后生成）
        if (imported > 0)
        {
            var ids = responses.Select(r => r.Id).ToList();
            var boardMap = await _db.CourseBoards
                .Where(b => ids.Contains(b.CourseOfferingId))
                .ToDictionaryAsync(b => b.CourseOfferingId, b => b.Id, cancellationToken);
            responses = responses.Select(r => r with
            {
                BoardId = boardMap.TryGetValue(r.Id, out var bid) ? bid : Guid.Empty
            }).ToList();
        }

        // 导入留痕（BR11）
        _db.ImportHistories.Add(new ImportHistory
        {
            UserId = userId,
            Source = string.IsNullOrWhiteSpace(request.Source) ? "ics" : request.Source,
            Status = ImportStatus.Success,
            ImportedCount = imported,
            CreatedAt = DateTime.Now
        });
        await _db.SaveChangesAsync(cancellationToken);

        return new IcsImportConfirmResponse(imported, responses);
    }

    /// <summary>
    /// 当前用户的 ICS 导入历史（BR11 可追溯），按时间倒序。
    /// </summary>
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

    /// <summary>某条排课在指定教学周是否生效（与前端 weeks.ts 的判定保持一致）。</summary>
    private static bool IsActiveInWeek(int startWeek, int endWeek, WeekPattern pattern, string? customWeeks, int week)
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

    /// <summary>解析逗号/中文逗号/空白分隔的自定义周次，去重排序，忽略非法值（1-60）。</summary>
    private static List<int> ParseCustomWeeks(string? value)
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
