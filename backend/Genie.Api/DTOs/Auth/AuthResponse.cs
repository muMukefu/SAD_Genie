using Genie.Api.Enums;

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

    /// <summary>
    /// 角色（C11）：前端据此判断是否展示管理员入口。管理员接口最终仍查库校验。
    /// </summary>
    public UserRole Role { get; set; } = UserRole.Student;
}
