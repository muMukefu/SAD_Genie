using Genie.Api.Services.Fetch;
using Genie.Api.Services.Ics;
using Xunit;

namespace Genie.Api.Tests;

/// <summary>
/// 学号密码抓取链路的纯函数单测：密码学混淆 + 课表清洗（与 tj-schedule 逐行对齐）。
/// 真实教务登录/抓取依赖网络，不在单测覆盖范围（需用户用真实凭据端到端验证）。
/// </summary>
public class TongjiCleanerTests
{
    [Fact]
    public void ParamHandler_相邻字符两两互换()
    {
        Assert.Equal("badc", TongjiCrypto.ParamHandler("abcd"));
        Assert.Equal("bac", TongjiCrypto.ParamHandler("abc"));   // 奇数长度末尾不动
        Assert.Equal("", TongjiCrypto.ParamHandler(""));
        Assert.Equal("12", TongjiCrypto.ParamHandler("21"));
    }

    [Fact]
    public void CleanTeacherName_去括号工号并顿号分割()
    {
        Assert.Equal("赵红颖", TongjiCleaner.CleanTeacherName("赵红颖(10124)"));
        Assert.Equal("赵红颖", TongjiCleaner.CleanTeacherName("赵红颖（10124）"));
        Assert.Equal("张三, 李四, 王五", TongjiCleaner.CleanTeacherName("张三、李四/王五"));
        Assert.Equal("", TongjiCleaner.CleanTeacherName(""));
    }

    [Fact]
    public void CleanLocation_优先教室名其次标签否则待定()
    {
        Assert.Equal("嘉定校区-教学楼A101", TongjiCleaner.CleanLocation("嘉定校区-教学楼A101", "label"));
        Assert.Equal("实验室", TongjiCleaner.CleanLocation("", "实验室"));
        Assert.Equal("待定", TongjiCleaner.CleanLocation("", ""));
    }

    [Fact]
    public void FirstMonday_非周一规整到当周周一()
    {
        // 2026-09-01 是周二 → 当周周一为 2026-08-31
        var ms = new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
        var monday = TongjiCleaner.FirstMonday(ms);
        Assert.Equal(new DateOnly(2026, 8, 31), monday);
        Assert.Equal(DayOfWeek.Monday, monday.DayOfWeek);
    }

    [Fact]
    public void ParseTermName_常见格式解析学年学期()
    {
        Assert.Equal(("2025-2026", "1"), TongjiCleaner.ParseTermName("2025-2026学年第一学期"));
        Assert.Equal(("2026-2027", "2"), TongjiCleaner.ParseTermName("2026-2027学年度第2学期"));
        Assert.Equal(("", ""), TongjiCleaner.ParseTermName(null));
        Assert.Equal(("", ""), TongjiCleaner.ParseTermName("未知学期"));
    }

    [Fact]
    public void ParseHolidayRanges_兜底覆盖国庆与次年元旦()
    {
        var holidays = TongjiCleaner.ParseHolidayRanges(new List<TongjiRawHoliday>(), calYear: 2026);
        // 国庆 10.1-10.7（7 天）+ 次年元旦 1.1-1.3（3 天）= 10 天
        Assert.Equal(10, holidays.Count);
        for (int d = 1; d <= 7; d++) Assert.Contains(new DateOnly(2026, 10, d), holidays);
        for (int d = 1; d <= 3; d++) Assert.Contains(new DateOnly(2027, 1, d), holidays);
    }

    [Fact]
    public void ExpandToEvents_离散展开并过滤节假日()
    {
        var firstMonday = new DateOnly(2026, 9, 14); // 周一
        var courses = new List<TongjiRawCourse>
        {
            new()
            {
                CourseName = "系统分析与设计",
                CourseCode = "CS301",
                TeacherName = "赵红颖(10124)",
                TimeTableList = new List<TongjiRawTimeTable>
                {
                    new() { DayOfWeek = 1, TimeStart = 7, TimeEnd = 8, Weeks = new List<int> { 1, 2, 3 }, RoomLable = "A101" }
                }
            }
        };

        // 无节假日 → 3 个事件
        var events = TongjiCleaner.ExpandToEvents(courses, firstMonday, new HashSet<DateOnly>());
        Assert.Equal(3, events.Count);
        Assert.All(events, e =>
        {
            Assert.Equal("系统分析与设计", e.Name);
            Assert.Equal("CS301", e.Code);
            Assert.Equal("赵红颖", e.Teacher);   // 工号已去
            Assert.Equal("A101", e.Location);
            Assert.Equal(1, e.DayOfWeek);
            Assert.Equal(7, e.StartPeriod);
            Assert.Equal(8, e.EndPeriod);
        });
        Assert.Equal(new[] { 1, 2, 3 }, events.Select(e => e.Week!.Value).OrderBy(w => w).ToArray());

        // 第 1 周周一（2026-09-14）是节假日 → 过滤掉，剩 2 个
        var holidays = new HashSet<DateOnly> { new(2026, 9, 14) };
        var filtered = TongjiCleaner.ExpandToEvents(courses, firstMonday, holidays);
        Assert.Equal(2, filtered.Count);
        Assert.DoesNotContain(filtered, e => e.Week == 1);
    }

    [Fact]
    public void ExpandToEvents_非法节次被跳过()
    {
        var firstMonday = new DateOnly(2026, 9, 14);
        var courses = new List<TongjiRawCourse>
        {
            new()
            {
                CourseName = "测试课",
                TimeTableList = new List<TongjiRawTimeTable>
                {
                    new() { DayOfWeek = 1, TimeStart = 99, TimeEnd = 99, Weeks = new List<int> { 1 } } // 节次 99 非法
                }
            }
        };
        var events = TongjiCleaner.ExpandToEvents(courses, firstMonday, new HashSet<DateOnly>());
        Assert.Empty(events);
    }
}
