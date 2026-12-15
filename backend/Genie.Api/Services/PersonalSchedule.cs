using Genie.Api.Data;
using Genie.Api.Enums;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services;

internal record PersonalSchedule(Guid CourseId, string Name, int DayOfWeek, int StartPeriod, int EndPeriod, string? Classroom)
{
    internal static async Task<List<PersonalSchedule>> OnDateAsync(GenieDbContext db, Guid userId, DateOnly date, CancellationToken ct)
    {
        var day = ((int)date.DayOfWeek + 6) % 7 + 1;
        var rows = await db.CourseSchedules.AsNoTracking()
            .Where(s => s.DayOfWeek == day && s.Enrollment.UserId == userId &&
                s.Enrollment.IsConfirmed && s.Enrollment.Status == EnrollmentStatus.Active)
            .OrderBy(s => s.StartPeriod)
            .Select(s => new { Slot = s, s.Enrollment.CourseOfferingId,
                Name = s.Enrollment.DisplayName ?? s.Enrollment.CourseOffering.Name,
                Monday = db.TermCalendars.Where(t => t.UserId == userId &&
                    t.AcademicYear == s.Enrollment.CourseOffering.AcademicYear &&
                    t.Semester == s.Enrollment.CourseOffering.Semester).Select(t => t.FirstWeekMonday).FirstOrDefault() })
            .ToListAsync(ct);
        return rows.Where(x => x.Monday == default || (date >= x.Monday &&
                ClassReminderPlanner.ActiveInWeek(x.Slot, (date.DayNumber - x.Monday.DayNumber) / 7 + 1)))
            .Select(x => new PersonalSchedule(x.CourseOfferingId, x.Name, day, x.Slot.StartPeriod,
                x.Slot.EndPeriod, x.Slot.Classroom)).ToList();
    }
}
