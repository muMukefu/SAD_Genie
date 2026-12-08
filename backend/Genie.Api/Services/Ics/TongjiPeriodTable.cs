namespace Genie.Api.Services.Ics;

/// <summary>
/// 同济大学本科生作息时间表（节次 → 时分），用于从 .ics 事件时间反推节次。
/// 数据来源：参考工具 tj-schedule 的 constants.py PERIOD_TIMES。
/// 每节 45 分钟，小课间 5 分钟，大课间 25 分钟。
/// </summary>
public static class TongjiPeriodTable
{
    public record Period(int No, TimeOnly Start, TimeOnly End);

    public static readonly IReadOnlyList<Period> Periods = new[]
    {
        new Period(1,  new TimeOnly(8,  0), new TimeOnly(8, 45)),
        new Period(2,  new TimeOnly(8, 50), new TimeOnly(9, 35)),
        new Period(3,  new TimeOnly(10, 0), new TimeOnly(10, 45)),
        new Period(4,  new TimeOnly(10,50), new TimeOnly(11, 35)),
        new Period(5,  new TimeOnly(13,30), new TimeOnly(14, 15)),
        new Period(6,  new TimeOnly(14,20), new TimeOnly(15, 5)),
        new Period(7,  new TimeOnly(15,30), new TimeOnly(16, 15)),
        new Period(8,  new TimeOnly(16,20), new TimeOnly(17, 5)),
        new Period(9,  new TimeOnly(18,30), new TimeOnly(19, 15)),
        new Period(10, new TimeOnly(19,20), new TimeOnly(20, 5)),
        new Period(11, new TimeOnly(20,10), new TimeOnly(20, 55)),
    };

    /// <summary>
    /// 由事件开始时分反推起始节次：精确命中节次开始时间则直接返回；
    /// 否则取开始时间不晚于事件的最大节次（向下取整）。
    /// </summary>
    public static int ResolveStartPeriod(TimeOnly t)
    {
        var exact = Periods.FirstOrDefault(p => p.Start == t);
        if (exact is not null) return exact.No;
        var floor = Periods.LastOrDefault(p => p.Start <= t);
        return floor?.No ?? 1;
    }

    /// <summary>
    /// 由事件结束时分反推结束节次：精确命中节次结束时间则直接返回；
    /// 否则取结束时间不早于事件的最小节次（向上取整）。
    /// </summary>
    public static int ResolveEndPeriod(TimeOnly t)
    {
        var exact = Periods.FirstOrDefault(p => p.End == t);
        if (exact is not null) return exact.No;
        var ceil = Periods.FirstOrDefault(p => p.End >= t);
        return ceil?.No ?? Periods[^1].No;
    }
}
