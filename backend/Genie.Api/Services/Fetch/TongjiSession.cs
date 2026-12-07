namespace Genie.Api.Services.Fetch;

/// <summary>同济教务一次登录会话的凭证，内存缓存 24h，永不落盘。</summary>
public record TongjiSession(
    string SessionId, string Uid, string Name, string AesKey, string AesIv,
    DateTimeOffset ExpiresAt)
{
    public bool IsExpired => DateTimeOffset.Now >= ExpiresAt;
}
