namespace Genie.Api.Services;

/// <summary>
/// 密码哈希服务（使用 BCrypt，自动加盐）
/// </summary>
public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string passwordHash);
}

public class PasswordHasher : IPasswordHasher
{
    public string Hash(string password)
    {
        // BCrypt 自动生成盐，成本因子 12（安全性与性能的平衡）
        return BCrypt.Net.BCrypt.HashPassword(password, workFactor: 12);
    }

    public bool Verify(string password, string passwordHash)
    {
        return BCrypt.Net.BCrypt.Verify(password, passwordHash);
    }
}
