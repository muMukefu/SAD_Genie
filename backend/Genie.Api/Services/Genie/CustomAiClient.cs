using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using Genie.Api.Controllers;
using Genie.Api.Data;
using Genie.Api.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Services.Genie;

public sealed class AiCredentials(GenieDbContext db, IDataProtectionProvider protection, CustomAiClient client)
{
    private IDataProtector Protector(Guid id, string url) =>
        protection.CreateProtector("Genie.CustomAi.v1", id.ToString(), url);

    internal string Key(User user) => Protector(user.Id, user.AiBaseUrl!).Unprotect(user.AiApiKeyCipher!);

    public async Task<string?> SaveAsync(Guid id, AiCredentialRequest input, CancellationToken ct)
    {
        var url = input.BaseUrl.Trim().TrimEnd('/');
        var model = input.Model.Trim();
        if (!CustomAiClient.ValidUrl(url) || url.Contains(input.ApiKey) || model.Contains(input.ApiKey)
            || model.Any(char.IsControl) || input.ApiKey.Any(c => c < 33 || c > 126))
            return "请检查 HTTPS 地址、模型名称和密钥格式。";
        var result = await client.ChatAsync(url, model, input.ApiKey, "Return OK.", "ping", true, ct);
        if (result.Error != null) return result.Error;
        var user = await db.Users.SingleAsync(u => u.Id == id, ct);
        user.AiApiKeyCipher = Protector(id, url).Protect(input.ApiKey);
        user.AiBaseUrl = url;
        user.AiModel = model;
        await db.SaveChangesAsync(ct);
        return null;
    }
}

public sealed class CustomAiClient(IHttpClientFactory factory)
{
    internal static bool ValidUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.UserInfo == "" && uri.Query == "" && uri.Fragment == "" && !uri.IsLoopback
        && uri.HostNameType == UriHostNameType.Dns;

    // 在建立连接时校验并直接使用解析到的公网 IP，避免二次解析或重定向访问内网。
    public static SocketsHttpHandler Handler() => new()
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
        ConnectCallback = async (context, ct) =>
        {
            var endpoint = context.DnsEndPoint;
            var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct);
            var address = addresses.FirstOrDefault(IsPublic) ?? throw new HttpRequestException();
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(address, endpoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }
    };

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var b = address.GetAddressBytes();
        if (b.Length == 16)
            return (b[0] & 0xe0) == 0x20 && !(b[0] == 0x20 && (b[1] == 2 || b[1] == 1 && b[2] == 0));
        return b[0] is not (0 or 10 or 127) && b[0] < 224
            && !(b[0] == 100 && b[1] is >= 64 and <= 127)
            && !(b[0] == 169 && b[1] == 254) && !(b[0] == 172 && b[1] is >= 16 and <= 31)
            && !(b[0] == 192 && b[1] is 0 or 168) && !(b[0] == 198 && b[1] is 18 or 19);
    }

    internal async Task<(string Text, string? Error)> ChatAsync(string url, string model, string key,
        string instructions, string input, bool probe, CancellationToken ct)
    {
        if (!ValidUrl(url)) return ("", "模型地址无效。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var client = factory.CreateClient("CustomAi");
            using var request = new HttpRequestMessage(HttpMethod.Post, url + "/chat/completions");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Content = JsonContent.Create(new
            {
                model, max_tokens = probe ? 4 : 800,
                messages = new[] { new { role = "system", content = instructions }, new { role = "user", content = input } }
            });
            using var response = await client.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return ("", response.StatusCode == HttpStatusCode.TooManyRequests
                    ? "模型配额或频率超限。" : $"模型请求失败（HTTP {(int)response.StatusCode}）。");
            using var result = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            var choice = result.RootElement.GetProperty("choices")[0];
            if (choice.TryGetProperty("finish_reason", out var stop) && stop.GetString() == "length")
                return ("", "模型输出超过 token 限制。");
            var text = choice.GetProperty("message").GetProperty("content").GetString();
            return string.IsNullOrWhiteSpace(text) || text.Contains(key)
                ? ("", "模型响应无效。") : (text, null);
        }
        catch (Exception) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
        catch (OperationCanceledException) { return ("", "模型请求超时。"); }
        catch (Exception) { return ("", "无法连接模型或响应格式无效。"); }
    }
}
