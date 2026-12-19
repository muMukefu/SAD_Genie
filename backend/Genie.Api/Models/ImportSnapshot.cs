namespace Genie.Api.Models;

public class ImportSnapshot
{
    public Guid Id { get; set; }
    public Guid EnrollmentId { get; set; }
    public string Source { get; set; } = "";
    public string SourceKey { get; set; } = "";
    public string ConfirmedSlots { get; set; } = "";
}

public class OfficialSlot
{
    public Guid Id { get; set; }
    public Guid CourseOfferingId { get; set; }
    public int Week { get; set; }
    public int DayOfWeek { get; set; }
    public int StartPeriod { get; set; }
    public int EndPeriod { get; set; }
    public string? Classroom { get; set; }
    public string? Teacher { get; set; }
}
