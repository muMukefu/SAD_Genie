using System.Reflection;
using Genie.Api.Services.Ics;
using Xunit;

namespace Genie.Api.Tests;

public class IcsParserTests
{
    private static string LoadSampleIcs()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().First(n => n.EndsWith("tongji_sample.ics", StringComparison.Ordinal));
        using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Fact]
    public void Parse_样例ics_解析出校历学年学期与课程()
    {
        var result = new IcsParser().Parse(LoadSampleIcs());

        Assert.Equal("2026-2027", result.AcademicYear);
        Assert.Equal("1", result.Semester);
        Assert.Equal(new DateOnly(2026, 9, 14), result.FirstWeekMonday);
        Assert.NotEmpty(result.Courses);
        // 教学周标尺（TRANSPARENT）不应被当成课程
        Assert.DoesNotContain(result.Courses, c => c.Name.Contains("教学周", StringComparison.Ordinal));
    }

    [Fact]
    public void Parse_系统分析与设计_周一7到8节聚合正确()
    {
        var result = new IcsParser().Parse(LoadSampleIcs());
        var course = result.Courses.FirstOrDefault(c => c.Name == "系统分析与设计");
        Assert.NotNull(course);
        Assert.NotEmpty(course!.Schedules);

        var monday = course.Schedules.FirstOrDefault(s => s.DayOfWeek == 1);
        Assert.NotNull(monday);
        Assert.Equal(7, monday!.StartPeriod);  // 15:30 = 第 7 节
        Assert.Equal(8, monday.EndPeriod);     // 17:05 = 第 8 节
        Assert.True(monday.StartWeek >= 1 && monday.EndWeek <= 30);
        Assert.True(monday.StartWeek <= monday.EndWeek);
    }

    [Fact]
    public void Parse_所有草稿节次与周几均在合法范围()
    {
        var result = new IcsParser().Parse(LoadSampleIcs());
        foreach (var course in result.Courses)
        foreach (var s in course.Schedules)
        {
            Assert.InRange(s.DayOfWeek, 1, 7);
            Assert.InRange(s.StartPeriod, 1, 11);
            Assert.InRange(s.EndPeriod, 1, 11);
            Assert.True(s.StartPeriod <= s.EndPeriod);
            Assert.InRange(s.StartWeek, 1, 30);
            Assert.InRange(s.EndWeek, 1, 30);
        }
    }

    [Fact]
    public void Parse_空文本_返回空()
    {
        var result = new IcsParser().Parse("");
        Assert.Empty(result.Courses);
    }

    [Fact]
    public void Parse_无教学周标尺时使用fallback周一()
    {
        var mini =
            "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" +
            "BEGIN:VEVENT\r\nUID:x@tongji\r\nSUMMARY:测试课\r\n" +
            "DTSTART;TZID=Asia/Shanghai:20260914T080000\r\n" +
            "DTEND;TZID=Asia/Shanghai:20260914T093500\r\n" +
            "END:VEVENT\r\nEND:VCALENDAR\r\n";

        var result = new IcsParser().Parse(mini, new DateOnly(2026, 9, 14));
        Assert.Equal(new DateOnly(2026, 9, 14), result.FirstWeekMonday);

        var course = Assert.Single(result.Courses);
        Assert.Equal("测试课", course.Name);
        var schedule = Assert.Single(course.Schedules);
        Assert.Equal(1, schedule.DayOfWeek);   // 2026-09-14 是周一
        Assert.Equal(1, schedule.StartPeriod); // 08:00 = 第 1 节
        Assert.Equal(2, schedule.EndPeriod);   // 09:35 = 第 2 节
        Assert.Equal(1, schedule.StartWeek);
        Assert.Equal(1, schedule.EndWeek);
    }
}
