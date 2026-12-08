namespace Genie.Api.Services.Fetch;

/// <summary>
/// 同济教务/统一身份认证相关常量，对齐 tj-schedule constants.py。
/// </summary>
public static class TongjiConstants
{
    public const string IamBaseUrl = "https://iam.tongji.edu.cn";
    public const string OneBaseUrl = "https://1.tongji.edu.cn";
    public const string EntityId = "SYS20230001";

    public const string BamUsernamePassword = "urn_oasis_names_tc_SAML_2.0_ac_classes_BAMUsernamePassword";

    public const string BrowserUserAgent =
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    public static readonly Dictionary<string, string> EntryHeaders = new()
    {
        { "User-Agent", BrowserUserAgent },
        { "Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8" },
        { "Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8" },
        { "Upgrade-Insecure-Requests", "1" },
        { "Sec-Fetch-Dest", "document" },
        { "Sec-Fetch-Mode", "navigate" },
        { "Sec-Fetch-Site", "none" },
        { "Sec-Fetch-User", "?1" },
    };

    public static readonly Dictionary<string, string> FormHeaders = new()
    {
        { "User-Agent", BrowserUserAgent },
        { "Accept", "application/json, text/javascript, */*; q=0.01" },
        { "Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8" },
        { "Content-Type", "application/x-www-form-urlencoded; charset=UTF-8" },
        { "X-Requested-With", "XMLHttpRequest" },
        { "Origin", IamBaseUrl },
        { "Sec-Fetch-Dest", "empty" },
        { "Sec-Fetch-Mode", "cors" },
        { "Sec-Fetch-Site", "same-origin" },
    };

    public static readonly Dictionary<string, string> SsoHeaders = new()
    {
        { "User-Agent", BrowserUserAgent },
        { "Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8" },
        { "Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8" },
        { "Upgrade-Insecure-Requests", "1" },
        { "Sec-Fetch-Dest", "document" },
        { "Sec-Fetch-Mode", "navigate" },
        { "Sec-Fetch-Site", "cross-site" },
    };
}
