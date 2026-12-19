using System.Text.Json;
using Genie.Api.Common;
using Genie.Api.DTOs.Courses;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services.Ics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Genie.Api.Services;

public partial class CourseService
{
    private record Preview(Guid User, IcsImportPreviewResponse Data, bool Official);
    private record Plan(Guid User, IcsImportConfirmRequest Request, bool Official, string Stamp);

    private async Task<IcsImportPreviewResponse> PreviewAsync(Guid user, string source, string year, string term,
        DateOnly? monday, List<IcsCourseDraft> courses, bool official, CancellationToken ct)
    {
        if (courses.Count == 0) throw new DomainException("来源为空，未更改课表");
        var key = Guid.NewGuid();
        var rows = new List<IcsCourseDraft>();
        term = SemesterNormalizer.Normalize(term);
        var existing = (await Mine(user).Include(e => e.Schedules).Where(e =>
            e.CourseOffering.AcademicYear == year).ToListAsync(ct))
            .Where(e => SemesterNormalizer.Same(e.CourseOffering.Semester, term)).ToList();
        foreach (var draft in courses)
        {
            var conflicts = existing.Where(e => !courses.Any(c => c.Code != null && c.Code.Trim() == e.CourseOffering.Code)
                && e.Schedules.Any(s => draft.Schedules.Any(d => d.DayOfWeek == s.DayOfWeek &&
                PeriodsOverlap(d.StartPeriod,d.EndPeriod,s.StartPeriod,s.EndPeriod) &&
                WeeksOverlap(d.StartWeek,d.EndWeek,d.WeekPattern,d.CustomWeeks,s.StartWeek,s.EndWeek,s.WeekPattern,s.CustomWeeks))))
                .Select(e => $"与「{e.CourseOffering.Name}」上课时间重叠").ToArray();
            rows.Add(draft with { AcademicYear = year, Semester = term, Conflicts = conflicts });
        }
        var result = new IcsImportPreviewResponse(source, year, term, monday, rows,
            rows.Sum(r => r.Conflicts.Count), key);
        _cache?.Set(key, new Preview(user, result, official), TimeSpan.FromMinutes(15));
        return result;
    }

    private static string Code(IcsCourseDraft d) => NormalizeText(d.Code) ?? throw new DomainException("请补齐课程号");
    private static string SourceKey(IcsImportConfirmRequest r, bool official)
        => official ? "urp" : "ics:" + (NormalizeText(r.SourceKey) ?? r.Source.Trim());

    private async Task<(TermCalendar Term, List<Enrollment> Removed, string Stamp, List<string> Changes)>
        Inspect(Guid user, IcsImportConfirmRequest r, bool official, CancellationToken ct)
    {
        if (r.Courses.Count == 0) throw new DomainException("请至少选择一门课程");
        if (r.FirstWeekMonday is DateOnly monday &&
            (monday.DayOfWeek != DayOfWeek.Monday || monday > DateOnly.MaxValue.AddDays(-210)))
            throw new DomainException("第一教学周的起始日期必须是有效的周一");
        var first = r.Courses[0];
        var year = first.AcademicYear.Trim();
        var semester = SemesterNormalizer.Normalize(first.Semester);
        if (year.Length == 0 || string.IsNullOrWhiteSpace(semester) || r.Courses.Any(d =>
            d.AcademicYear.Trim() != year || !SemesterNormalizer.Same(d.Semester, semester) ||
            string.IsNullOrWhiteSpace(d.Name) || d.Schedules.Count == 0))
            throw new DomainException("请核对学期、课程名和完整排课");
        var term = await Term(user, year, semester, ct);
        var entries = (await Mine(user).Include(e => e.Schedules).Where(e => e.CourseOffering.AcademicYear == year)
            .OrderBy(e => e.Id).ToListAsync(ct))
            .Where(e => SemesterNormalizer.Same(e.CourseOffering.Semester, semester)).ToList();
        var groups = r.Courses.GroupBy(Code).ToList();
        var codes = groups.Select(g => g.Key).ToHashSet();
        var removed = entries.Where(e => e.Snapshot?.SourceKey == SourceKey(r, official) &&
            !codes.Contains(e.CourseOffering.Code!)).ToList();
        var removedIds = removed.Select(e => e.Id).ToArray();
        var todos = await _db.Todos.Where(t => t.OwnerUserId == user && t.Scope == EventScope.Personal &&
            t.LinkedEnrollmentId.HasValue && removedIds.Contains(t.LinkedEnrollmentId.Value))
            .OrderBy(t => t.Id).Select(t => new { t.Id, t.Title }).ToListAsync(ct);
        var stamp = JsonSerializer.Serialize(new { term.ScheduleRevision, Entries = entries.Select(e => new { e.Id, e.Revision }), todos });
        var changes = groups.Select(group =>
        {
            var code = group.Key;
            var old = entries.FirstOrDefault(e => e.CourseOffering.Code == code);
            var name = group.First().Name;
            if (old == null) return $"新增 {code} {name}";
            var before = TeachersByLesson(old.Schedules);
            var after = TeachersByLesson(Inputs(group).Select(i => Slot(old, i, i.CustomWeeks)));
            var changed = after.Keys.Intersect(before.Keys).Count(k => before[k] != after[k]);
            var teacherChange = changed == 0 ? "" : $"，更新教师 {changed} 次";
            return $"覆盖 {code} {name}（新增或恢复 {after.Keys.Except(before.Keys).Count()} 次，移除 {before.Keys.Except(after.Keys).Count()} 次{teacherChange}）";
        }).ToList();
        changes.AddRange(removed.Select(e => $"退课 {e.CourseOffering.Code} {e.CourseOffering.Name}"));
        changes.AddRange(todos.Select(t => $"删除关联待办「{t.Title}」"));
        return (term, removed, stamp, changes);
    }

    public async Task<ImportPlan> PlanAsync(Guid user, IcsImportConfirmRequest request, CancellationToken ct)
    {
        if (_cache?.Get(request.Token) is not Preview p || p.User != user) throw Stale();
        if (!p.Official && (string.IsNullOrWhiteSpace(request.SourceKey) || request.SourceKey.Length > 100))
            throw new DomainException("请填写日历来源名称");
        if (request.Courses.Count != p.Data.Courses.Count) throw new DomainException("请同步完整来源");
        // The browser can supply missing codes, never substitute a partial list or impersonate URP.
        request.Source = p.Data.Source;
        request.FirstWeekMonday = p.Data.FirstWeekMonday;
        request.Courses = p.Data.Courses.Select((d, i) =>
        {
            var input = request.Courses[i];
            return d with { Code = NormalizeText(d.Code) ?? Code(input),
                AcademicYear = p.Official ? d.AcademicYear : input.AcademicYear,
                Semester = p.Official ? d.Semester : input.Semester };
        }).ToList();
        var state = await Inspect(user, request, p.Official, ct);
        var key = Guid.NewGuid();
        _cache.Set(key, new Plan(user, request, p.Official, state.Stamp), TimeSpan.FromMinutes(5));
        return new ImportPlan(key, state.Changes);
    }

    private static Dictionary<(int Week, int Day, int Start, int End, string? Room), string?> TeachersByLesson(
        IEnumerable<CourseSchedule> schedules) => schedules.SelectMany(Expand)
        .GroupBy(s => (s.Week, s.Day, s.Start, s.End, s.Room))
        .ToDictionary(g => g.Key, g => IcsCourseAggregator.MergeTeachers(g.Select(s => s.Teacher)));

    private static IEnumerable<(int Week, int Day, int Start, int End, string? Room, string? Teacher)> Expand(CourseSchedule s)
    {
        for (int w = s.StartWeek; w <= s.EndWeek; w++)
            if (IsActiveInWeek(s.StartWeek, s.EndWeek, s.WeekPattern, s.CustomWeeks, w))
                yield return (w, s.DayOfWeek, s.StartPeriod, s.EndPeriod, s.Classroom, s.Teacher);
    }

    private static List<WeekScheduleInput> Inputs(IEnumerable<IcsCourseDraft> drafts)
    {
        var slots = drafts.SelectMany(d => d.Schedules.Select(s => new WeekScheduleInput
        {
            DayOfWeek = s.DayOfWeek, StartPeriod = s.StartPeriod, EndPeriod = s.EndPeriod,
            StartWeek = s.StartWeek, EndWeek = s.EndWeek, WeekPattern = s.WeekPattern,
            CustomWeeks = s.CustomWeeks, Classroom = NormalizeText(s.Classroom),
            Teacher = NormalizeText(s.Teacher) ?? NormalizeText(d.Teacher)
        })).ToList();
        var normalized = NormalizeScheduleInputs(slots);
        var result = new List<WeekScheduleInput>();
        foreach (var group in normalized.GroupBy(s =>
            (s.Input.DayOfWeek, s.Input.StartPeriod, s.Input.EndPeriod, s.Input.Classroom)))
        {
            // 补号后原本不同的草稿可能包含同一课次。按周合并合授教师，不能丢掉后来的教师。
            var byWeek = new SortedDictionary<int, List<WeekScheduleInput>>();
            foreach (var (input, customWeeks) in group)
            {
                var active = Enumerable.Range(input.StartWeek, input.EndWeek - input.StartWeek + 1)
                    .Where(w => IsActiveInWeek(input.StartWeek, input.EndWeek, input.WeekPattern, customWeeks, w)).ToArray();
                if (active.Length == 0) throw new DomainException("排课没有有效周次");
                foreach (var week in active)
                {
                    if (!byWeek.TryGetValue(week, out var rows)) byWeek[week] = rows = [];
                    rows.Add(input);
                }
            }
            if (byWeek.Values.All(rows => rows.Count == 1))
            {
                result.AddRange(group.Select(s => s.Input));
                continue;
            }
            foreach (var joint in byWeek.GroupBy(pair => IcsCourseAggregator.MergeTeachers(pair.Value.Select(s => s.Teacher))))
            {
                var weeks = joint.Select(pair => pair.Key).ToList();
                var (pattern, custom) = IcsCourseAggregator.ClassifyWeekPattern(weeks, weeks[0], weeks[^1]);
                result.Add(new WeekScheduleInput
                {
                    DayOfWeek = group.Key.DayOfWeek, StartPeriod = group.Key.StartPeriod, EndPeriod = group.Key.EndPeriod,
                    Classroom = group.Key.Classroom, Teacher = joint.Key, StartWeek = weeks[0], EndWeek = weeks[^1],
                    WeekPattern = pattern, CustomWeeks = custom
                });
            }
        }
        return result;
    }

    public async Task<IcsImportConfirmResponse> ConfirmIcsImportAsync(Guid userId, IcsImportConfirmRequest request,
        CancellationToken cancellationToken)
    {
        var ct = cancellationToken;
        var plan = _cache?.Get(request.Token) as Plan;
        if ((_http?.HttpContext != null || request.Token != Guid.Empty) && plan?.User != userId) throw Stale();
        var r = plan?.Request ?? request;
        var official = plan?.Official == true;
        var state = await Inspect(userId, r, official, ct);
        if (plan != null && state.Stamp != plan.Stamp) throw Stale();
        var term = state.Term;
        term.ScheduleRevision++;
        if (r.FirstWeekMonday is DateOnly monday) term.FirstWeekMonday = monday;
        var groups = r.Courses.GroupBy(Code).ToList();
        var incoming = groups.ToDictionary(g => g.Key, g => Inputs(g));
        var codes = incoming.Keys.ToList();
        var replaced = await Mine(userId).Where(e => codes.Contains(e.CourseOffering.Code!)).Select(e => e.Id).ToListAsync(ct);
        replaced.AddRange(state.Removed.Select(e => e.Id));
        await EnsureNoConflictsAsync(userId, NormalizeScheduleInputs(incoming.Values.SelectMany(i => i).ToList()),
            null, new CourseOffering { AcademicYear = term.AcademicYear, Semester = term.Semester }, ct, replaced.ToArray());
        foreach (var e in state.Removed) await Archive(e, ct);
        var ids = new List<Guid>();
        var newlyConfirmed = new List<Guid>();
        foreach (var group in groups)
        {
            // ICS 缺号时同一门课可能在预览后才补成同号，不能只取第一位教师。
            var d = group.First() with
            {
                Teacher = IcsCourseAggregator.MergeTeachers(incoming[group.Key]
                    .OrderBy(x => x.StartWeek).ThenBy(x => x.DayOfWeek).ThenBy(x => x.StartPeriod).Select(x => x.Teacher))
            };
            var course = await Resolve(group.Key, d.Name, d.Teacher, term.AcademicYear, term.Semester, ct);
            var e = await Join(userId, course, ct);
            if (!e.IsConfirmed) newlyConfirmed.Add(course.Id);
            Activate(e);
            e.Revision++;
            e.Source = official ? EnrollmentSource.Urp : EnrollmentSource.ICS;
            e.DisplayName = d.Name == course.Name || official ? null : d.Name;
            if (!string.IsNullOrWhiteSpace(d.Teacher)) e.TeacherNote = d.Teacher == course.Teacher || official ? null : d.Teacher;
            var rows = NormalizeScheduleInputs(incoming[group.Key]).Select(n => Slot(e,n.Input,n.CustomWeeks)).ToList();
            var old = await _db.CourseSchedules.Where(s => s.EnrollmentId == e.Id).ToListAsync(ct);
            foreach (var row in rows)
            {
                var match = old.FirstOrDefault(s => ScheduleSignature(s) == ScheduleSignature(row));
                if (match != null)
                {
                    // 仅换老师时保留排课 ID 和既有提醒。
                    match.Teacher = row.Teacher;
                    old.Remove(match);
                }
                else _db.CourseSchedules.Add(row);
            }
            foreach (var stale in old)
            {
                stale.IsDeleted = true;
                await CancelClasses(userId, stale.Id, ct);
            }
            if (official)
            {
                course.Name = d.Name;
                course.Teacher = d.Teacher;
                course.CourseBoard!.Name = d.Name;
                course.OfficialSlots.Clear();
                foreach (var slot in rows.SelectMany(Expand))
                    course.OfficialSlots.Add(new OfficialSlot { Week = slot.Week, DayOfWeek = slot.Day,
                        StartPeriod = slot.Start, EndPeriod = slot.End, Classroom = slot.Room, Teacher = slot.Teacher });
            }
            e.Snapshot ??= new ImportSnapshot();
            e.Snapshot.Source = official ? "urp" : "ics";
            e.Snapshot.SourceKey = SourceKey(r, official);
            e.Snapshot.ConfirmedSlots = JsonSerializer.Serialize(incoming[group.Key]);
            ids.Add(course.Id);
        }
        _db.ImportHistories.Add(new ImportHistory { UserId = userId, Source = r.Source, Status = ImportStatus.Success,
            ImportedCount = ids.Count, CreatedAt = DateTime.Now });
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);
        await _db.SaveChangesAsync(ct);
        if (newlyConfirmed.Count > 0)
        {
            var notifications = await _db.Todos.Where(t => t.Scope == EventScope.Course &&
                t.CourseOfferingId.HasValue && newlyConfirmed.Contains(t.CourseOfferingId.Value) &&
                t.Status == TodoStatus.Published).ToListAsync(ct);
            foreach (var notification in notifications)
                await _reminderPlanner.RebuildAsync(notification, userId, ct);
        }
        await transaction.CommitAsync(ct);
        _cache?.Remove(request.Token);
        return new IcsImportConfirmResponse(ids.Count, (await GetMineAsync(userId,ct)).Where(c => ids.Contains(c.Id)).ToList());
    }
}
