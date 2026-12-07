using System.Security.Cryptography;
using System.Text;

namespace Genie.Api.Services.Fetch;

/// <summary>
/// 复刻 tj-schedule auth.py 的密码学逻辑，用于同济 IAM 登录与课表抓取。
/// 所有方法与 Python 源逐行对齐，保证加密结果一致。
/// </summary>
public static class TongjiCrypto
{
    /// <summary>
    /// 同济教务特定参数混淆：相邻字符两两偶位互换（与 Python param_handler 一致）。
    /// 例："abcd" → "badc"（索引 0↔1，2↔3）。
    /// </summary>
    public static string ParamHandler(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length - 1; i += 2)
            (chars[i], chars[i + 1]) = (chars[i + 1], chars[i]);
        return new string(chars);
    }

    /// <summary>
    /// 用会话返回的 aesKey/aesIv 对学号做 AES-128-CBC 加密（PKCS7 填充），返回 base64。
    /// 对齐 Python encrypt_student_code：key/iv 先经 ParamHandler，明文为 urlencode(uid)。
    /// </summary>
    public static string EncryptStudentCode(string uid, string aesKey, string aesIv)
    {
        var key = Encoding.UTF8.GetBytes(ParamHandler(aesKey));
        var iv = Encoding.UTF8.GetBytes(ParamHandler(aesIv));
        // urllib.parse.quote_plus：学号为纯数字无空格，EscapeDataString 结果等价
        var plain = Encoding.UTF8.GetBytes(Uri.EscapeDataString(uid));

        using var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = key;
        aes.IV = iv;

        using var encryptor = aes.CreateEncryptor();
        var encrypted = encryptor.TransformFinalBlock(plain, 0, plain.Length);
        return Convert.ToBase64String(encrypted);
    }

    /// <summary>
    /// 用 IAM 下发的 RSA 公钥（PEM）对密码做 PKCS#1 v1.5 加密，返回 base64。
    /// 对齐 Python：RSA.import_key(pem) + PKCS1_v1_5 + encrypt。
    /// </summary>
    public static string EncryptPassword(string password, string publicKeyPem)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(publicKeyPem);
        var plain = Encoding.UTF8.GetBytes(password);
        var encrypted = rsa.Encrypt(plain, RSAEncryptionPadding.Pkcs1);
        return Convert.ToBase64String(encrypted);
    }
}
