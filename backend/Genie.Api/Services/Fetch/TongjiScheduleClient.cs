using System.Text.Json;

namespace Genie.Api.Services.Fetch;

/// <summary>
/// 复刻 tj-schedule api.py：用登录会话抓取校历 / 节假日 / 课表原始数据。
/// 所有请求复用调用方传入的共享 HttpClient（含 sessionid cookie），并带 X-Token / Referer。
/// 仅负责 HTTP 与反序列化，清洗与聚合交给 ScheduleFetcher。
/// </summary>
internal class TongjiScheduleClient
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>校验缓存的会话是否仍然有效（code==200）。</summary>
    public async Task<bool> ValidateSessionAsync(HttpClient client, TongjiSession session)
    {
        try
        {
            using var req = NewGet($"{TongjiConstants.OneBaseUrl}/api/sessionservice/session/getSessionUser", session);
            using var resp = await client.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return false;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement.TryGetProperty("code", out var code)
                   && code.ValueKind == JsonValueKind.Number && code.GetInt32() == 200;
        }
        catch { return false; }
    }

    /// <summary>当前学期校历（含学期起始日、年份）。data 顶层包 schoolCalendar 子对象。</summary>
    public async Task<TongjiCurrentTermResponse> GetCurrentTermCalendarAsync(HttpClient client, TongjiSession session)
    {
        var data = await GetDataElementAsync(client, session,
            $"{TongjiConstants.OneBaseUrl}/api/baseresservice/schoolCalendar/currentTermCalendar");
        return data.Deserialize<TongjiCurrentTermResponse>(JsonOpts)
               ?? throw new InvalidOperationException("校历数据为空");
    }

    /// <summary>所有可用学期校历列表（供前端下拉选择）。data 为数组。</summary>
    public async Task<List<TongjiRawCalendar>> GetCalendarListAsync(HttpClient client, TongjiSession session)
    {
        var data = await GetDataElementAsync(client, session,
            $"{TongjiConstants.OneBaseUrl}/api/baseresservice/schoolCalendar/list");
        return data.ValueKind == JsonValueKind.Array
            ? data.Deserialize<List<TongjiRawCalendar>>(JsonOpts) ?? new()
            : new();
    }

    /// <summary>指定年份的节假日原始区间（beginDay/endDay 为毫秒时间戳）。</summary>
    public async Task<List<TongjiRawHoliday>> GetHolidaysAsync(HttpClient client, TongjiSession session, int year)
    {
        var data = await GetDataElementAsync(client, session,
            $"{TongjiConstants.OneBaseUrl}/api/baseresservice/holiday/queryHolidayByYear?year={year}");
        return data.Deserialize<List<TongjiRawHoliday>>(JsonOpts) ?? new();
    }

    /// <summary>指定学期的学生课表（学号经 AES 加密后作为 studentCode 参数）。</summary>
    public async Task<List<TongjiRawCourse>> GetStudentTimetableAsync(
        HttpClient client, TongjiSession session, int calendarId)
    {
        var studentCode = TongjiCrypto.EncryptStudentCode(session.Uid, session.AesKey, session.AesIv);
        var encoded = Uri.EscapeDataString(studentCode);
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var url = $"{TongjiConstants.OneBaseUrl}/api/electionservice/reportManagement/findStudentTimetab" +
                  $"?calendarId={calendarId}&studentCode={encoded}&_t={ts}";
        var data = await GetDataElementAsync(client, session, url);
        return data.ValueKind == JsonValueKind.Array
            ? data.Deserialize<List<TongjiRawCourse>>(JsonOpts) ?? new()
            : new();
    }

    private static async Task<JsonElement> GetDataElementAsync(
        HttpClient client, TongjiSession session, string url)
    {
        using var req = NewGet(url, session);
        using var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        if (doc.RootElement.TryGetProperty("data", out var data))
            return data.Clone(); // 脱离 JsonDocument 生命周期
        throw new InvalidOperationException("教务响应缺少 data 字段");
    }

    private static HttpRequestMessage NewGet(string url, TongjiSession session)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd(TongjiConstants.BrowserUserAgent);
        req.Headers.Accept.ParseAdd("application/json, text/plain, */*");
        req.Headers.Add("X-Token", session.SessionId);
        req.Headers.Referrer = new Uri($"{TongjiConstants.OneBaseUrl}/workbench");
        return req;
    }
}
