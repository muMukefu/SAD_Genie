using System.ComponentModel.DataAnnotations;

namespace Genie.Api.Models;

/// <summary>
/// 某用户某学期的教学周锚点：第一教学周的周一。
/// 课表只记录「周几 + 第几周」，要把课次换算成具体日期必须先有它；
/// 该值在导入课表时从校历（教务抓取的 beginDay / ICS 的事件日期）得到，导入后落库供其它模块查询。
/// </summary>
public class TermCalendar
{
    [ConcurrencyCheck] public long ScheduleRevision { get; set; }
    [Key]
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    [Required, MaxLength(20)]
    public string AcademicYear { get; set; } = string.Empty;

    /// <summary>学期，统一存归一后的数字写法（1/2/3）。</summary>
    [Required, MaxLength(20)]
    public string Semester { get; set; } = string.Empty;

    public DateOnly FirstWeekMonday { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public User User { get; set; } = null!;
}
