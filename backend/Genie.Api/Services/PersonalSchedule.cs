using Genie.Api.Common;
using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

internal record PersonalSchedule(Guid CourseId, string Name, string AcademicYear, string Semester,
    DateOnly FirstWeekMonday, CourseSchedule Slot)
{
    internal static async Task<List<PersonalSchedule>> OnDateAsync(GenieDbContext db, Guid userId, DateOnly date, CancellationToken ct)
    {
        var rows = await ForWeekdaysAsync(db, userId, new[] { Weekday(date) }, ct);
        return OnDate(rows, date).ToList();
    }

    // 多日查询只读取一次本人的排课，逐日按各自的校历筛选。缺少校历时保留候选，供调用方标记待核对。
    internal static IEnumerable<PersonalSchedule> OnDate(IEnumerable<PersonalSchedule> rows, DateOnly date)
    {
        var day = Weekday(date);
        return rows.Where(row => row.Slot.DayOfWeek == day &&
            (row.FirstWeekMonday == default || (date >= row.FirstWeekMonday &&
                CourseService.IsActiveInWeek(row.Slot, (date.DayNumber - row.FirstWeekMonday.DayNumber) / 7 + 1))));
    }

    private static int Weekday(DateOnly date) => ((int)date.DayOfWeek + 6) % 7 + 1;

    internal static (string Year, string Semester) TermKey(string year, string semester)
        => (year.Trim(), SemesterNormalizer.Normalize(semester));

    internal static async Task<Dictionary<(string Year, string Semester), DateOnly>> CalendarDatesAsync(
        GenieDbContext db, Guid userId, CancellationToken ct)
    {
        var calendars = await db.TermCalendars.AsNoTracking()
            .Where(t => t.UserId == userId && t.FirstWeekMonday != default)
            .Select(t => new { t.AcademicYear, t.Semester, t.FirstWeekMonday })
            .ToListAsync(ct);
        // 历史写法归一后可能重合。日期不一致时交给调用方提示核对。
        return calendars.GroupBy(t => TermKey(t.AcademicYear, t.Semester))
            .Where(group => group.Select(t => t.FirstWeekMonday).Distinct().Count() == 1)
            .ToDictionary(group => group.Key, group => group.First().FirstWeekMonday);
    }

    internal static async Task<List<PersonalSchedule>> ForWeekdaysAsync(GenieDbContext db, Guid userId,
        int[] weekdays, CancellationToken ct)
    {
        var rows = await db.CourseSchedules.AsNoTracking()
            .Where(s => weekdays.Contains(s.DayOfWeek) && s.Enrollment.UserId == userId &&
                s.Enrollment.IsConfirmed && s.Enrollment.Status == EnrollmentStatus.Active)
            .OrderBy(s => s.StartPeriod)
            .Select(s => new PersonalSchedule(s.Enrollment.CourseOfferingId,
                s.Enrollment.DisplayName ?? s.Enrollment.CourseOffering.Name,
                s.Enrollment.CourseOffering.AcademicYear, s.Enrollment.CourseOffering.Semester, default, s))
            .ToListAsync(ct);
        if (rows.Count == 0) return rows;
        var calendars = await CalendarDatesAsync(db, userId, ct);
        return rows.Select(row => row with
        {
            FirstWeekMonday = calendars.GetValueOrDefault(TermKey(row.AcademicYear, row.Semester))
        }).ToList();
    }
}
