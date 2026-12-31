using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.AspNetCore.WebUtilities;

namespace Genie.Api.Services.Fetch;

/// <summary>
/// 复刻 tj-schedule auth.py 的 8 步同济 IAM SSO 登录流程。
/// 调用方需传入共享的 <see cref="HttpClient"/>（带 CookieContainer、AllowAutoRedirect=false）
/// 和对应的 <see cref="CookieContainer"/>，以便与后续课表抓取共享 cookie。
/// 失败时抛出带中文提示的异常，密码不在任何异常消息中出现。
/// </summary>
public class TongjiAuthClient
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);

    /// <summary>执行完整登录，返回会话凭证。密码仅用于本次加密，调用后不再保留。</summary>
    public async Task<TongjiSession> LoginAsync(
        HttpClient client, CookieContainer cookies, string username, string password)
    {
        client.Timeout = RequestTimeout;

        // 1) 入口：跟随重定向到 IAM 登录页，解析 chain_url / authnLcKey / rsa_url / spAuthChainCode
        string chainUrl;
        string html;
        using (var entryReq = new HttpRequestMessage(HttpMethod.Get,
            $"{TongjiConstants.OneBaseUrl}/api/ssoservice/system/loginIn"))
        {
            AddHeaders(entryReq, TongjiConstants.EntryHeaders);
            using var entryResp = await SendFollowAsync(client, entryReq);
            chainUrl = entryResp.RequestMessage?.RequestUri?.ToString()
                ?? throw new InvalidOperationException("无法获取统一身份认证页面地址");
            html = await entryResp.Content.ReadAsStringAsync();
        }

        if (!Uri.TryCreate(chainUrl, UriKind.Absolute, out var loginUri) ||
            loginUri.GetLeftPart(UriPartial.Authority) != TongjiConstants.IamBaseUrl)
            throw new InvalidOperationException("统一认证地址异常");

        var authnLcKey = chainUrl.Split('=').LastOrDefault() ?? "";
        var (rsaUrl, spAuthChainCode) = ParseAuthPage(html);
        if (string.IsNullOrEmpty(rsaUrl) || string.IsNullOrEmpty(spAuthChainCode) || string.IsNullOrEmpty(authnLcKey))
            throw new InvalidOperationException("未能从统一身份认证页面解析出加密特征");

        // 2) RSA 公钥 → 加密密码
        var pubkeyPem = await FetchRsaPublicKeyAsync(client, rsaUrl);
        var encryptedPassword = TongjiCrypto.EncryptPassword(password, pubkeyPem);

        // 3) 提交凭据，检查 loginFailed
        var authPayload = new Dictionary<string, string>
        {
            ["j_username"] = username,
            ["j_password"] = encryptedPassword,
            ["j_checkcode"] = "请输入验证码",
            ["op"] = "login",
            ["spAuthChainCode"] = spAuthChainCode,
            ["authnLcKey"] = authnLcKey,
        };
        using (var authReq = new HttpRequestMessage(HttpMethod.Post, chainUrl)
        {
            Content = new FormUrlEncodedContent(authPayload)
        })
        {
            AddHeaders(authReq, TongjiConstants.FormHeaders);
            authReq.Headers.Referrer = new Uri(chainUrl);
            using var authResp = await client.SendAsync(authReq);
            var authText = await authResp.Content.ReadAsStringAsync();
            var fields = ParseAuthResponse(authText);
            var loginFailed = fields.GetValueOrDefault("loginFailed", "").Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(loginFailed) && loginFailed != "false")
                throw new UnauthorizedAccessException(
                    fields.GetValueOrDefault("authnErrorTip") ?? "学号或密码错误");
        }

        // 4) AuthnEngine 跳转，取 Location
        string locationUrl;
        var engineUrl = $"{TongjiConstants.IamBaseUrl}/idp/AuthnEngine" +
                        $"?currentAuth={TongjiConstants.BamUsernamePassword}" +
                        $"&authnLcKey={authnLcKey}&entityId={TongjiConstants.EntityId}";
        using (var engineReq = new HttpRequestMessage(HttpMethod.Post, engineUrl)
        {
            Content = new FormUrlEncodedContent(authPayload)
        })
        {
            AddHeaders(engineReq, TongjiConstants.FormHeaders);
            using var engineResp = await client.SendAsync(engineReq);
            locationUrl = engineResp.Headers.Location?.ToString()
                ?? throw new InvalidOperationException("认证跳转异常，未获取到重定向地址");
        }

        // 5) 跟随到 ssologin，解析 token / uid / ts
        string token, uid, ts;
        using (var ssoReq = new HttpRequestMessage(HttpMethod.Get, locationUrl))
        {
            AddHeaders(ssoReq, TongjiConstants.SsoHeaders);
            using var ssoResp = await SendFollowAsync(client, ssoReq);
            var ssologinUrl = ssoResp.RequestMessage?.RequestUri?.ToString()
                ?? throw new InvalidOperationException("SSO 回调地址异常");
            var query = QueryHelpers.ParseQuery(new Uri(ssologinUrl).Query);
            token = query["token"].FirstOrDefault() ?? "";
            uid = query["uid"].FirstOrDefault() ?? "";
            ts = query["ts"].FirstOrDefault() ?? "";
        }
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(ts))
            throw new InvalidOperationException("SSO 回调缺少 token/uid/ts 参数");

        // 6) 用 token 换 sessionid
        string sessionId;
        using (var sessionReq = new HttpRequestMessage(HttpMethod.Post,
            $"{TongjiConstants.OneBaseUrl}/api/sessionservice/session/login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = token, ["uid"] = uid, ["ts"] = ts,
            })
        })
        {
            sessionReq.Headers.UserAgent.ParseAdd(TongjiConstants.BrowserUserAgent);
            sessionReq.Headers.Accept.ParseAdd("application/json, text/plain, */*");
            sessionReq.Headers.TryAddWithoutValidation("Origin", TongjiConstants.OneBaseUrl);
            sessionReq.Headers.Referrer = new Uri($"{TongjiConstants.OneBaseUrl}/ssologin");
            using var sessionResp = await client.SendAsync(sessionReq);
            sessionId = cookies.GetCookies(new Uri(TongjiConstants.OneBaseUrl))
                .FirstOrDefault(c => c.Name == "sessionid")?.Value ?? "";
            if (string.IsNullOrEmpty(sessionId))
                sessionId = TryExtractSessionId(await sessionResp.Content.ReadAsStringAsync());
        }
        if (string.IsNullOrEmpty(sessionId))
            throw new InvalidOperationException("登录成功但未获取到会话凭证");

        // 7) 拉取用户信息：姓名 / aesKey / aesIv / 真实 uid
        var (name, aesKey, aesIv, realUid) = await FetchSessionUserAsync(client, sessionId, uid);
        if (string.IsNullOrEmpty(aesKey) || string.IsNullOrEmpty(aesIv))
            throw new InvalidOperationException("会话信息缺少 AES 密钥，无法加密学号");

        return new TongjiSession(sessionId, realUid, name, aesKey, aesIv,
            DateTimeOffset.Now.AddHours(23.5));
    }

    private static async Task<(string name, string aesKey, string aesIv, string uid)> FetchSessionUserAsync(
        HttpClient client, string sessionId, string fallbackUid)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get,
            $"{TongjiConstants.OneBaseUrl}/api/sessionservice/session/getSessionUser");
        req.Headers.UserAgent.ParseAdd(TongjiConstants.BrowserUserAgent);
        req.Headers.Accept.ParseAdd("application/json, text/plain, */*");
        req.Headers.Add("X-Token", sessionId);
        req.Headers.Referrer = new Uri($"{TongjiConstants.OneBaseUrl}/workbench");
        using var resp = await client.SendAsync(req);
        return ParseSessionUser(await resp.Content.ReadAsStringAsync(), fallbackUid);
    }

    private static (string rsaUrl, string spAuthChainCode) ParseAuthPage(string html)
    {
        string rsaUrl = "", spAuthChainCode = "";
        foreach (var rawLine in html.Split('\n'))
        {
            var line = rawLine.Trim();
            if (rsaUrl.Length == 0 && line.Contains("crypt.js", StringComparison.Ordinal))
            {
                var parts = line.Split(new[] { "src=\"" }, StringSplitOptions.None);
                if (parts.Length > 1)
                {
                    var raw = parts[1].Split('"')[0];
                    rsaUrl = $"{TongjiConstants.IamBaseUrl}/idp/{raw}";
                }
            }
            if (line.Contains("#spAuthChainCode1", StringComparison.Ordinal))
            {
                var parts = line.Split('\'');
                if (parts.Length > 1) spAuthChainCode = parts[1];
            }
        }
        return (rsaUrl, spAuthChainCode);
    }

    private static async Task<string> FetchRsaPublicKeyAsync(HttpClient client, string rsaUrl)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, rsaUrl);
        req.Headers.UserAgent.ParseAdd(TongjiConstants.BrowserUserAgent);
        using var resp = await client.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimStart();
            if (line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.IndexOf("encrypt.setPublicKey", StringComparison.Ordinal) < 0) continue;
            var parts = line.Split('\'');
            if (parts.Length > 1)
                return $"-----BEGIN PUBLIC KEY-----\n{parts[1]}\n-----END PUBLIC KEY-----";
        }
        throw new InvalidOperationException("无法解析 RSA 公钥脚本");
    }

    private static Dictionary<string, string> ParseAuthResponse(string text)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(text);
            foreach (var prop in doc.RootElement.EnumerateObject())
                result[prop.Name] = prop.Value.ValueKind == JsonValueKind.Null ? "" : prop.Value.ToString();
            return result;
        }
        catch { }
        try
        {
            var xml = XDocument.Parse(text);
            if (xml.Root != null)
                foreach (var el in xml.Root.Elements())
                    result[el.Name.LocalName] = el.Value?.Trim() ?? "";
        }
        catch { }
        return result;
    }

    private static string TryExtractSessionId(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                return data.TryGetProperty("sessionid", out var sid) ? sid.GetString() ?? "" : "";
        }
        catch { }
        return "";
    }

    private static (string name, string aesKey, string aesIv, string uid) ParseSessionUser(
        string json, string fallbackUid)
    {
        string name = "未知用户", aesKey = "", aesIv = "", uid = fallbackUid;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return (name, aesKey, aesIv, uid);
            aesKey = data.TryGetProperty("aesKey", out var k) ? k.GetString() ?? "" : "";
            aesIv = data.TryGetProperty("aesIv", out var v) ? v.GetString() ?? "" : "";
            if (data.TryGetProperty("uid", out var u) && u.ValueKind == JsonValueKind.String)
                uid = u.GetString() ?? fallbackUid;
            if (data.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object)
            {
                if (user.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
                    name = n.GetString() ?? name;
                if (string.IsNullOrEmpty(uid) && user.TryGetProperty("uid", out var uu)
                    && uu.ValueKind == JsonValueKind.String)
                    uid = uu.GetString() ?? fallbackUid;
            }
        }
        catch { }
        return (name, aesKey, aesIv, uid);
    }

    private static void AddHeaders(HttpRequestMessage req, Dictionary<string, string> headers)
    {
        foreach (var kv in headers)
        {
            if (kv.Key == "Content-Type") continue; // 由 Content 自身设置
            req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
        }
    }

    /// <summary>手动跟随 301/302/303/307/308 重定向（handler 已禁用自动重定向）。</summary>
    private static async Task<HttpResponseMessage> SendFollowAsync(
        HttpClient client, HttpRequestMessage initial, int maxRedirects = 10)
    {
        var response = await client.SendAsync(initial);
        var currentUri = initial.RequestUri!;
        int redirects = 0;
        while (IsRedirect(response.StatusCode) && response.Headers.Location != null && redirects < maxRedirects)
        {
            var location = response.Headers.Location;
            var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
            response.Dispose();
            var next = new HttpRequestMessage(HttpMethod.Get, nextUri);
            response = await client.SendAsync(next);
            currentUri = nextUri;
            redirects++;
        }
        return response;
    }

    private static bool IsRedirect(HttpStatusCode code) =>
        code is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.RedirectMethod
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
}
