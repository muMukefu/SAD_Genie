using Genie.Api.Data;
using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;
using Genie.Api.Models;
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
}

public class CourseService : ICourseService
{
    private readonly GenieDbContext _db;
    private readonly IReminderPlanner _reminderPlanner;

    public CourseService(GenieDbContext db, IReminderPlanner reminderPlanner)
    {
        _db = db;
        _reminderPlanner = reminderPlanner;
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
}
