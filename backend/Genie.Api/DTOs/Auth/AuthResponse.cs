namespace Genie.Api.DTOs.Auth;

/// <summary>
/// 认证响应（注册/登录成功后返回）
/// 扁平化结构，前端可直接访问字段
/// </summary>
public class AuthResponse
{
    /// <summary>
    /// JWT Token
    /// </summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>
    /// 用户 ID
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// 邮箱
    /// </summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>
    /// 昵称
    /// </summary>
    public string Nickname { get; set; } = string.Empty;
}
