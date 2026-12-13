using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Genie.Api.Enums;
using Microsoft.IdentityModel.Tokens;

namespace Genie.Api.Services;

/// <summary>
/// JWT Token 生成服务
/// </summary>
public interface ITokenService
{
    string GenerateToken(Guid userId, string email, UserRole role = UserRole.Student);
}

public class TokenService : ITokenService
{
    private readonly IConfiguration _config;

    public TokenService(IConfiguration config)
    {
        _config = config;
    }

    public string GenerateToken(Guid userId, string email, UserRole role = UserRole.Student)
    {
        var key = _config["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key 未配置");
        var issuer = _config["Jwt:Issuer"] ?? "Genie.Api";
        var audience = _config["Jwt:Audience"] ?? "Genie.Client";
        var expiresInMinutes = int.Parse(_config["Jwt:ExpiresInMinutes"] ?? "1440");

        // 注意：role 写入 token 仅用于前端展示与第一道过滤；管理员接口最终仍以查库 Role 为准，
        // 避免 24h token 窗口内降权滞后（C11 决策）。
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),  // 用户 ID
            new Claim(JwtRegisteredClaimNames.Email, email),            // 邮箱
            new Claim(ClaimTypes.Role, role.ToString()),                // 角色
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
        };

        var keyBytes = Encoding.UTF8.GetBytes(key);
        var signingKey = new SymmetricSecurityKey(keyBytes);
        var credentials = new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: issuer,
            audience: audience,
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(expiresInMinutes),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
