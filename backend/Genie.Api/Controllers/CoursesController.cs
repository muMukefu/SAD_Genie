using Genie.Api.Data;
using Microsoft.EntityFrameworkCore;
using Genie.Api.DTOs.Courses;
using Genie.Api.DTOs.Events;
using Genie.Api.Enums;
using Genie.Api.Extensions;
using Genie.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Genie.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/courses")]
public class CoursesController : ControllerBase
{
    private readonly ICourseService _courseService;
    private readonly ITodoService _eventService;

    public CoursesController(ICourseService courseService, ITodoService eventService)
    {
        _courseService = courseService;
        _eventService = eventService;
    }

    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup([FromServices] GenieDbContext db, [FromQuery] string code, CancellationToken ct)
    {
        var course = await db.CourseOfferings.AsNoTracking().Include(c => c.OfficialSlots)
            .SingleOrDefaultAsync(c => c.Code == code.Trim(), ct);
        if (course == null) return NoContent();
        var schedules = course.OfficialSlots.GroupBy(s => new { s.DayOfWeek, s.StartPeriod, s.EndPeriod, s.Classroom, s.Teacher })
            .Select(g => new { g.Key.DayOfWeek, g.Key.StartPeriod, g.Key.EndPeriod, g.Key.Classroom, g.Key.Teacher,
                StartWeek = g.Min(s => s.Week), EndWeek = g.Max(s => s.Week), WeekPattern = WeekPattern.Custom,
                CustomWeeks = string.Join(",", g.Select(s => s.Week).Order()) });
        return Ok(new { course.Name, course.Teacher, course.AcademicYear, course.Semester, schedules });
    }

    [HttpGet("terms/version")]
    public async Task<IActionResult> Version([FromServices] GenieDbContext db, string academicYear, string semester, CancellationToken ct)
    {
        var user = User.GetUserId();
        return Ok(await db.TermCalendars.Where(t => t.UserId == user && t.AcademicYear == academicYear &&
            t.Semester == semester).Select(t => t.ScheduleRevision).SingleOrDefaultAsync(ct));
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CourseResponse>>> GetMine(CancellationToken cancellationToken)
    {
        return Ok(await _courseService.GetMineAsync(User.GetUserId(), cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<CourseResponse>> Create(CreateCourseRequest request, CancellationToken cancellationToken)
    {
        var course = await _courseService.CreateAsync(User.GetUserId(), request, cancellationToken);
        return CreatedAtAction(nameof(GetMine), new { }, course);
    }

    [HttpPost("{courseId:guid}/enroll")]
    public async Task<IActionResult> Enroll(Guid courseId, CancellationToken cancellationToken)
    {
        return await _courseService.EnrollAsync(User.GetUserId(), courseId, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    /// <summary>
    /// 课程内事件（考试/作业/调课），仅已加入课程的学生可见。
    /// </summary>
    [HttpGet("{courseId:guid}/events")]
    public async Task<ActionResult<IReadOnlyList<TodoResponse>>> GetEvents(
        Guid courseId, [FromQuery] TodoType? type, CancellationToken cancellationToken)
    {
        if (!await _courseService.IsEnrolledAsync(User.GetUserId(), courseId, cancellationToken))
            return NotFound();

        return Ok(await _eventService.GetVisibleAsync(User.GetUserId(), type, null, null,
            courseId, null, null, cancellationToken));
    }

    /// <summary>
    /// 确认课程（BR1）：Pending → Confirmed，生成板块并触发提醒。仅已选课成员可操作。
    /// </summary>
    [HttpPost("{courseId:guid}/confirm")]
    public async Task<ActionResult<CourseResponse>> Confirm(Guid courseId, CancellationToken cancellationToken)
    {
        var result = await _courseService.ConfirmAsync(User.GetUserId(), courseId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 获取课程排课（课表网格）。仅已选课成员可见。
    /// </summary>
    [HttpGet("{courseId:guid}/schedule")]
    public async Task<ActionResult<IReadOnlyList<CourseScheduleResponse>>> GetSchedule(Guid courseId, CancellationToken cancellationToken)
    {
        var result = await _courseService.GetScheduleAsync(User.GetUserId(), courseId, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 编辑本人显示名与教师备注，显式 null 恢复默认值。
    /// </summary>
    [HttpPut("{courseId:guid}")]
    public async Task<ActionResult<CourseResponse>> Update(Guid courseId, [FromBody] UpdateCourseRequest request, CancellationToken cancellationToken)
    {
        var result = await _courseService.UpdateAsync(User.GetUserId(), courseId, request, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 归档本人选课并删除关联个人待办，保留公共课程。
    /// </summary>
    [HttpDelete("{courseId:guid}")]
    public async Task<IActionResult> Delete(Guid courseId, CancellationToken cancellationToken)
    {
        var ok = await _courseService.DeleteAsync(User.GetUserId(), courseId, cancellationToken);
        return ok ? NoContent() : NotFound();
    }

    /// <summary>
    /// 批量退课：一次退掉选中的多门课程（课表导入后可一键清空），清理语义与单门退课一致。
    /// 未选修的课程会被跳过，返回提交数 / 去重后数量 / 实际退课成功数。
    /// </summary>
    [HttpPost("batch-unenroll")]
    public async Task<ActionResult<BatchUnenrollResponse>> BatchUnenroll(
        BatchUnenrollRequest request, CancellationToken cancellationToken)
    {
        return Ok(await _courseService.BatchUnenrollAsync(User.GetUserId(), request, cancellationToken));
    }

    /// <summary>
    /// 一键抓取（design 功能①主路径）：学号 + IAM 密码登录同济教务系统抓课表，
    /// 返回课程草稿预览（不入库）。密码仅内存使用，不落盘。确认入库请调用
    /// POST import/ics/confirm 并在 body 传 Source = "urp"。
    /// body 可选传 calendarId（从 import/fetch/terms 下拉选择），不传则默认当前学期。
    /// 抓取失败可降级到 POST import/ics（.ics 文件上传兜底）。
    /// </summary>
    [HttpPost("import/fetch")]
    [RequestSizeLimit(8192)]
    public async Task<ActionResult<IcsImportPreviewResponse>> FetchFromUrp(
        UrpFetchRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.StudentId) || string.IsNullOrWhiteSpace(request.Password))
            return BadRequest(new ProblemDetails { Title = "学号和密码不能为空" });

        try
        {
            var result = await _courseService.PreviewFromUrpAsync(
                User.GetUserId(), request.StudentId.Trim(), request.Password,
                null, request.TermName, cancellationToken);
            return Ok(result);
        }
        catch (Exception ex)
        {
            return ImportError(ex);
        }
        finally { request.Password = string.Empty; }
    }

    /// <summary>
    /// 获取可选学期列表（供前端下拉选择）：用学号 + IAM 密码登录后拉取校历列表，
    /// 返回 [{calendarId, name, year, term, isCurrent}]。密码仅内存使用，不落盘。
    /// </summary>
    [HttpPost("import/fetch/terms")]
    [RequestSizeLimit(8192)]
    public async Task<ActionResult<UrpTermListResponse>> FetchTerms(
        UrpFetchRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.StudentId) || string.IsNullOrWhiteSpace(request.Password))
            return BadRequest(new ProblemDetails { Title = "学号和密码不能为空" });

        try
        {
            var terms = await _courseService.GetUrpTermsAsync(
                User.GetUserId(), request.StudentId.Trim(), request.Password, cancellationToken);
            return Ok(new UrpTermListResponse(terms));
        }
        catch (Exception ex)
        {
            return ImportError(ex);
        }
        finally { request.Password = string.Empty; }
    }

    // Do not echo upstream exception messages, which may contain SSO URLs or identifiers.
    private ActionResult ImportError(Exception error) => error switch
    {
        UnauthorizedAccessException => BadRequest(new ProblemDetails { Detail = "教务认证未通过，请检查学号、IAM 密码或统一认证状态。" }),
        OperationCanceledException => StatusCode(504, new ProblemDetails { Detail = "教务请求超时，请稍后再试。" }),
        _ => StatusCode(502, new ProblemDetails { Detail = "暂时无法获取教务数据，请稍后重试或使用 ICS 导入。" })
    };

    /// <summary>
    /// ICS 导入预览：上传 .ics 文件（form file）或粘贴文本（form text），
    /// 解析为课程草稿返回，不入库。可选 query 覆盖学年学期/第 1 教学周周一。
    /// </summary>
    [HttpPost("import/ics")]
    public async Task<ActionResult<IcsImportPreviewResponse>> PreviewImport(
        [FromForm] IFormFile? file,
        [FromForm] string? text,
        [FromQuery] string? academicYear,
        [FromQuery] string? semester,
        [FromQuery] string? firstMonday,
        CancellationToken cancellationToken)
    {
        string? icsText = null;
        string source;
        if (file is not null && file.Length > 0)
        {
            using var reader = new StreamReader(file.OpenReadStream());
            icsText = await reader.ReadToEndAsync(cancellationToken);
            source = file.FileName;
        }
        else if (!string.IsNullOrWhiteSpace(text))
        {
            icsText = text;
            source = "text";
        }
        else
        {
            return BadRequest(new ProblemDetails { Title = "需上传 .ics 文件或提供 text 文本" });
        }

        DateOnly? fm = DateOnly.TryParse(firstMonday, out var parsedMonday) ? parsedMonday : null;

        var result = await _courseService.PreviewIcsImportAsync(
            User.GetUserId(), icsText, source, academicYear, semester, fm, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// 核对来源、本人课次变更及退课关联删除清单，返回短期确认令牌。
    /// </summary>
    [HttpPost("import/plan")]
    public async Task<ActionResult<ImportPlan>> Plan(IcsImportConfirmRequest request, CancellationToken ct)
        => Ok(await _courseService.PlanAsync(User.GetUserId(), request, ct));

    [HttpPost("import/ics/confirm")]
    public async Task<ActionResult<IcsImportConfirmResponse>> ConfirmImport(
        IcsImportConfirmRequest request, CancellationToken cancellationToken)
    {
        if (request.Token == Guid.Empty)
            return BadRequest(new ProblemDetails { Title = "请先预览并核对同步清单" });

        var result = await _courseService.ConfirmIcsImportAsync(User.GetUserId(), request, cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// 手动按周录入排课（UC3 手动维护课表的排课部分）：给已有课程追加一条或多条排课，
    /// 支持周次区间 / 单双周 / 自定义周，弥补手动建课无法录入排课的缺口。
    /// 保留旧路由，检查整个学期的全部有效周次。
    /// </summary>
    /// <remarks>
    /// 已废弃：请改用 POST /api/courses/{courseId}/schedules（全周冲突校验，无需基准周）。
    /// 保留仅为兼容尚未切换的前端调用，待前端全部迁移后删除。
    /// </remarks>
    [Obsolete("已废弃：请改用 POST /api/courses/{courseId}/schedules")]
    [HttpPost("week/{week:int}/import")]
    public async Task<ActionResult<WeekImportResponse>> ImportByWeek(
        int week, WeekImportRequest request, CancellationToken cancellationToken)
    {
        var result = await _courseService.ImportSchedulesAsync(
            User.GetUserId(), week, request, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 给已有课程追加排课：一次可提交多条，做全周冲突校验（与本人已有课表或同批录入项有真实重叠即 400）。
    /// 仅已选课成员可操作；课程不存在或未选课返回 404。
    /// </summary>
    [HttpPost("{courseId:guid}/schedules")]
    public async Task<ActionResult<IReadOnlyList<CourseScheduleResponse>>> AddSchedules(
        Guid courseId, AddSchedulesRequest request, CancellationToken cancellationToken)
    {
        var result = await _courseService.AddSchedulesAsync(
            User.GetUserId(), courseId, request, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 修改单条排课（整体覆盖该时间槽），冲突校验会排除这条排课自身。
    /// 仅已选课成员可操作；课程或排课不存在返回 404。
    /// </summary>
    [HttpPut("{courseId:guid}/schedules/{scheduleId:guid}")]
    public async Task<ActionResult<CourseScheduleResponse>> UpdateSchedule(
        Guid courseId, Guid scheduleId, WeekScheduleInput request, CancellationToken cancellationToken)
    {
        var result = await _courseService.UpdateScheduleAsync(
            User.GetUserId(), courseId, scheduleId, request, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>删除单条排课。仅已选课成员可操作；课程或排课不存在返回 404。</summary>
    [HttpDelete("{courseId:guid}/schedules/{scheduleId:guid}")]
    public async Task<IActionResult> DeleteSchedule(
        Guid courseId, Guid scheduleId, CancellationToken cancellationToken)
    {
        return await _courseService.DeleteScheduleAsync(User.GetUserId(), courseId, scheduleId, cancellationToken)
            ? NoContent()
            : NotFound();
    }

    /// <summary>
    /// 查询某学期的教学周锚点（第一教学周周一）。课表只存「周几 + 第几周」，
    /// 换算成具体日期必须有它；该值在导入课表时随课程落库。
    /// 未导入过（没有日期信息）时返回 404。
    /// </summary>
    [HttpGet("terms/calendar")]
    public async Task<ActionResult<TermCalendarResponse>> GetTermCalendar(
        [FromQuery] string? academicYear, [FromQuery] string? semester, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(academicYear) || string.IsNullOrWhiteSpace(semester))
            return BadRequest(new ProblemDetails { Title = "缺少 academicYear 或 semester" });

        var result = await _courseService.GetTermCalendarAsync(
            User.GetUserId(), academicYear, semester, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>
    /// 当前用户的 ICS 导入历史（BR11 可追溯）。
    /// </summary>
    [HttpGet("import/history")]
    public async Task<ActionResult<IReadOnlyList<ImportHistoryItemResponse>>> GetImportHistory(CancellationToken cancellationToken)
    {
        return Ok(await _courseService.GetImportHistoryAsync(User.GetUserId(), cancellationToken));
    }
}
