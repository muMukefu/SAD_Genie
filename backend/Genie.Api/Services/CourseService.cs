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

    /// <summary>
    /// 手动新建课程：课程信息与排课安排一次性写入。
    /// - 排课至少一条：课表按排课渲染，没有排课的课程在课表上不可见；
    /// - 排课做「全周」冲突校验（不再依赖某一基准周），与本人已有课表或本批录入项有真实重叠即拒绝；
    /// - 课程仍为 Pending（BR1），确认后才生成板块、触发提醒。
    /// </summary>
    public async Task<CourseResponse> CreateAsync(Guid userId, CreateCourseRequest request, CancellationToken cancellationToken)
    {
        if (request.Schedules.Count == 0)
            throw new DomainException("请至少添加一条排课");

        var normalized = NormalizeScheduleInputs(request.Schedules);
        await EnsureNoConflictsAsync(userId, normalized, null, cancellationToken);

        var course = new CourseOffering
        {
            Name = request.Name.Trim(),
            Code = request.Code?.Trim(),
            Teacher = request.Teacher?.Trim(),
            AcademicYear = request.AcademicYear.Trim(),
            Semester = SemesterNormalizer.Normalize(request.Semester),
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

        foreach (var (s, customWeeks) in normalized)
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
                CustomWeeks = customWeeks,
                Classroom = string.IsNullOrWhiteSpace(s.Classroom) ? null : s.Classroom.Trim()
            });
        }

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
    /// 追加排课（全周冲突校验）：一次可提交多条，与本人已有课表或同批录入项有真实时间重叠即拒绝。
    /// 返回 null 表示课程不存在或未选课。
    /// </summary>
    public async Task<IReadOnlyList<CourseScheduleResponse>?> AddSchedulesAsync(
        Guid userId, Guid courseId, AddSchedulesRequest request, CancellationToken cancellationToken)
    {
        if (!await IsEnrolledAsync(userId, courseId, cancellationToken))
            return null;

        if (request.Schedules.Count == 0)
            throw new DomainException("没有可录入的排课");

        var normalized = NormalizeScheduleInputs(request.Schedules);
        await EnsureNoConflictsAsync(userId, normalized, null, cancellationToken);

        var entities = normalized.Select(item => new CourseSchedule
        {
            CourseOfferingId = courseId,
            DayOfWeek = item.Input.DayOfWeek,
            StartPeriod = item.Input.StartPeriod,
            EndPeriod = item.Input.EndPeriod,
            StartWeek = item.Input.StartWeek,
            EndWeek = item.Input.EndWeek,
            WeekPattern = item.Input.WeekPattern,
            CustomWeeks = item.CustomWeeks,
            Classroom = string.IsNullOrWhiteSpace(item.Input.Classroom) ? null : item.Input.Classroom.Trim()
        }).ToList();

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
        if (!await IsEnrolledAsync(userId, courseId, cancellationToken))
            return null;

        var schedule = await _db.CourseSchedules
            .FirstOrDefaultAsync(s => s.Id == scheduleId && s.CourseOfferingId == courseId, cancellationToken);
        if (schedule is null)
            return null;

        var normalized = NormalizeScheduleInputs(new[] { input });
        await EnsureNoConflictsAsync(userId, normalized, scheduleId, cancellationToken);

        var (item, customWeeks) = normalized[0];
        schedule.DayOfWeek = item.DayOfWeek;
        schedule.StartPeriod = item.StartPeriod;
        schedule.EndPeriod = item.EndPeriod;
        schedule.StartWeek = item.StartWeek;
        schedule.EndWeek = item.EndWeek;
        schedule.WeekPattern = item.WeekPattern;
        schedule.CustomWeeks = customWeeks;
        schedule.Classroom = string.IsNullOrWhiteSpace(item.Classroom) ? null : item.Classroom.Trim();

        await _db.SaveChangesAsync(cancellationToken);
        return ToScheduleResponse(schedule);
    }

    /// <summary>删除单条排课。返回 false 表示未选课、课程不存在或排课不属于该课程。</summary>
    public async Task<bool> DeleteScheduleAsync(
        Guid userId, Guid courseId, Guid scheduleId, CancellationToken cancellationToken)
    {
        if (!await IsEnrolledAsync(userId, courseId, cancellationToken))
            return false;

        var schedule = await _db.CourseSchedules
            .FirstOrDefaultAsync(s => s.Id == scheduleId && s.CourseOfferingId == courseId, cancellationToken);
        if (schedule is null)
            return false;

        _db.CourseSchedules.Remove(schedule);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static CourseScheduleResponse ToScheduleResponse(CourseSchedule schedule)
        => new(schedule.Id, schedule.DayOfWeek, schedule.StartPeriod, schedule.EndPeriod,
            schedule.StartWeek, schedule.EndWeek, schedule.WeekPattern, schedule.CustomWeeks, schedule.Classroom);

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
            course.Semester = SemesterNormalizer.Normalize(request.Semester);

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
    /// 单门退课的核心逻辑（不负责保存）：取消本人在该课程的待发送提醒 → 删除选课记录 →
    /// 若退课后无人选课，清理课程本体、板块、排课与待办（由 EF 级联删除）。
    /// 返回 false 表示当前用户未选修该课程。
    /// </summary>
    private async Task<bool> UnenrollCoreAsync(Guid userId, Guid courseId, CancellationToken cancellationToken)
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
        // 学期写法归一：ICS 里的「第一学期」与教务抓取的「1」视为同一学期
        parsed.Semester = SemesterNormalizer.Normalize(parsed.Semester);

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
    /// 逐条校验并规范化排课输入：自定义周次去重排序并限定在起止周内。
    /// 非法时抛 <see cref="DomainException"/>，校验口径与手动按周录入排课一致。
    /// </summary>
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
        Guid? excludeScheduleId,
        CancellationToken cancellationToken)
    {
        var scheduleQuery = _db.Enrollments
            .Where(e => e.UserId == userId && e.Status == EnrollmentStatus.Active)
            .SelectMany(e => e.CourseOffering.Schedules);
        if (excludeScheduleId is Guid excluded)
            scheduleQuery = scheduleQuery.Where(s => s.Id != excluded);

        var mySchedules = await scheduleQuery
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

        var conflicts = new List<string>();
        for (int i = 0; i < normalized.Count; i++)
        {
            var s = normalized[i].Input;

            foreach (var existing in mySchedules)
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
                        $"第 {j + 1} 条与第 {i + 1} 条排课在周{ToChineseWeekday(s.DayOfWeek)} " +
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

    /// <summary>
    /// 确认导入：把（可能编辑过的）课程草稿写入 DB。
    /// - 课程身份 = 名称 + 课程代码 + 教师 + 学年 + 学期（空值严格全等），
    ///   不再只按「名称+学年+学期」全局查重，避免不同账号/不同教学班写成同一门课而互相覆盖；
    /// - 匹配到已有课程 → 只补选课与缺失的排课，不覆盖已有字段和已有排课；
    /// - 未匹配到 → 新建 CourseOffering（导入即 Confirmed，生成板块）+ CourseSchedule + Enrollment；
    /// - 写 ImportHistory 留痕（BR11）。
    /// </summary>
    public async Task<IcsImportConfirmResponse> ConfirmIcsImportAsync(
        Guid userId, IcsImportConfirmRequest request, CancellationToken cancellationToken)
    {
        var responses = new List<CourseResponse>();
        int imported = 0;
        var enrollmentSource = request.Source == "urp" ? EnrollmentSource.Urp : EnrollmentSource.ICS;
        if (request.FirstWeekMonday is DateOnly monday
            && (monday.DayOfWeek != DayOfWeek.Monday || monday > DateOnly.MaxValue.AddDays(-210)))
            throw new DomainException("第一教学周的起始日期必须是有效的周一");

        // 同一批草稿里身份相同的先合并成一门课：EF 查询看不到尚未 SaveChanges 的新实体，
        // 逐条查库会把同一门课重复建成多条。
        var groups = request.Courses
            .GroupBy(draft => new
            {
                Name = draft.Name.Trim(),
                Code = NormalizeText(draft.Code),
                Teacher = NormalizeText(draft.Teacher),
                draft.AcademicYear,
                Semester = SemesterNormalizer.Normalize(draft.Semester)
            })
            .ToList();

        foreach (var group in groups)
        {
            // 同一学年下先取候选再在内存里比学期：库里可能还留着「第一学期」这类历史写法，
            // 直接 SQL 精确比较会把同一学期当成两个。
            var candidates = await _db.CourseOfferings
                .Where(course => course.AcademicYear == group.Key.AcademicYear)
                .ToListAsync(cancellationToken);
            var existing = candidates.FirstOrDefault(course =>
                course.Name == group.Key.Name
                && course.Code == group.Key.Code
                && course.Teacher == group.Key.Teacher
                && SemesterNormalizer.Same(course.Semester, group.Key.Semester));

            CourseOffering course;
            if (existing is not null)
            {
                // 命中已有课程：不覆盖名称/代码/教师等字段，保持原样
                course = existing;
            }
            else
            {
                course = new CourseOffering
                {
                    Name = group.Key.Name,
                    Code = group.Key.Code,
                    Teacher = group.Key.Teacher,
                    AcademicYear = group.Key.AcademicYear,
                    Semester = group.Key.Semester,
                    Status = CourseStatus.Confirmed   // 用户已在预览核对，导入即确认
                };
                _db.CourseOfferings.Add(course);
                _db.CourseBoards.Add(new CourseBoard { Name = course.Name, CourseOffering = course });
            }

            var enrollment = await _db.Enrollments.FirstOrDefaultAsync(e => e.UserId == userId
                && e.CourseOfferingId == course.Id, cancellationToken);
            if (enrollment is null)
            {
                _db.Enrollments.Add(new Enrollment
                {
                    UserId = userId,
                    CourseOffering = course,
                    Status = EnrollmentStatus.Active,
                    Source = enrollmentSource
                });
            }
            else if (enrollment.Status != EnrollmentStatus.Active)
            {
                enrollment.Status = EnrollmentStatus.Active;
                enrollment.Source = enrollmentSource;
            }

            // 排课按「周几+节次+周次+周模式+教室」判定是否已存在：只补本次草稿里缺失的时间槽，
            // 已有排课既不覆盖也不删除，这样共用同一门课的两个账号都不会丢自己的上课时间。
            var existingSchedules = await _db.CourseSchedules
                .Where(s => s.CourseOfferingId == course.Id)
                .ToListAsync(cancellationToken);
            var seenSchedules = existingSchedules
                .Select(ScheduleSignature)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var s in group.SelectMany(draft => draft.Schedules))
            {
                var schedule = new CourseSchedule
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
                };
                if (!seenSchedules.Add(ScheduleSignature(schedule)))
                    continue;
                _db.CourseSchedules.Add(schedule);
            }

            imported++;
            responses.Add(new CourseResponse(course.Id, course.Name, course.Code, course.Teacher,
                course.AcademicYear, course.Semester, course.Status, Guid.Empty));
        }

        if (imported > 0)
            await _db.SaveChangesAsync(cancellationToken);

        // 记录本学期的教学周锚点（第一教学周周一）：课表只有周次，换算具体日期必须有它。
        if (request.FirstWeekMonday is DateOnly firstMonday && groups.Count > 0)
            await UpsertTermCalendarAsync(userId, groups[0].Key.AcademicYear, groups[0].Key.Semester,
                firstMonday, cancellationToken);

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
        var calendar = await _db.TermCalendars
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.UserId == userId
                && item.AcademicYear == year
                && item.Semester == term, cancellationToken);

        return calendar is null
            ? null
            : new TermCalendarResponse(calendar.AcademicYear, calendar.Semester, calendar.FirstWeekMonday);
    }

    /// <summary>写入/更新某学期的教学周锚点（按 用户 + 学年 + 学期 唯一）。</summary>
    private async Task UpsertTermCalendarAsync(Guid userId, string academicYear, string semester,
        DateOnly firstWeekMonday, CancellationToken cancellationToken)
    {
        var calendar = await _db.TermCalendars
            .FirstOrDefaultAsync(item => item.UserId == userId
                && item.AcademicYear == academicYear
                && item.Semester == semester, cancellationToken);

        if (calendar is null)
        {
            _db.TermCalendars.Add(new TermCalendar
            {
                UserId = userId,
                AcademicYear = academicYear,
                Semester = semester,
                FirstWeekMonday = firstWeekMonday
            });
        }
        else if (calendar.FirstWeekMonday != firstWeekMonday)
        {
            calendar.FirstWeekMonday = firstWeekMonday;
            calendar.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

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
