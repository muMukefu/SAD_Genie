using System.Text.Json.Serialization;

namespace Genie.Api.Services.Fetch;

// 同济教务接口返回的原始数据结构（仅用于反序列化，清洗在 ScheduleFetcher）。
// 字段全部可空，避免服务端缺字段导致反序列化失败。

// currentTermCalendar 接口的 data 顶层结构：{ simpleName, calendarId, schoolCalendar:{...} }
// 真正的学期 id / 起始日 / 年份都在 schoolCalendar 子对象里（对齐 wizard.py:92）。
internal class TongjiCurrentTermResponse
{
    [JsonPropertyName("schoolCalendar")] public TongjiRawCalendar? SchoolCalendar { get; set; }
    [JsonPropertyName("simpleName")] public string? SimpleName { get; set; }
    [JsonPropertyName("termName")] public string? TermName { get; set; }
    [JsonPropertyName("calendarId")] public int? CalendarId { get; set; } // 顶层兜底
}

// data.schoolCalendar 子对象 / schoolCalendar/list 的数组元素
internal class TongjiRawCalendar
{
    [JsonPropertyName("id")] public int? Id { get; set; }
    [JsonPropertyName("calendarId")] public int? CalendarId { get; set; }
    [JsonPropertyName("beginDay")] public long? BeginDay { get; set; }
    [JsonPropertyName("year")] public int? Year { get; set; }
    [JsonPropertyName("term")] public int? Term { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
}

internal class TongjiRawHoliday
{
    [JsonPropertyName("beginDay")] public long? BeginDay { get; set; }
    [JsonPropertyName("endDay")] public long? EndDay { get; set; }
}

internal class TongjiRawTimeTable
{
    [JsonPropertyName("dayOfWeek")] public int? DayOfWeek { get; set; }
    [JsonPropertyName("timeStart")] public int? TimeStart { get; set; }
    [JsonPropertyName("timeEnd")] public int? TimeEnd { get; set; }
    [JsonPropertyName("weeks")] public List<int>? Weeks { get; set; }
    [JsonPropertyName("teacherName")] public string? TeacherName { get; set; }
    [JsonPropertyName("roomIdI18n")] public string? RoomIdI18n { get; set; }
    [JsonPropertyName("roomLable")] public string? RoomLable { get; set; }
}

internal class TongjiRawCourse
{
    [JsonPropertyName("courseName")] public string? CourseName { get; set; }
    [JsonPropertyName("courseCode")] public string? CourseCode { get; set; }
    [JsonPropertyName("className")] public string? ClassName { get; set; }
    [JsonPropertyName("credits")] public double? Credits { get; set; }
    [JsonPropertyName("teacherName")] public string? TeacherName { get; set; }
    [JsonPropertyName("timeTableList")] public List<TongjiRawTimeTable>? TimeTableList { get; set; }
}
