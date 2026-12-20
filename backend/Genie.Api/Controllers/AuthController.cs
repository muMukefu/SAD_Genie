using Genie.Api.Data;
using Genie.Api.DTOs.Auth;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api.Controllers;

/// <summary>
/// 认证模块：注册、登录
/// </summary>
[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly GenieDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokenService;

    public AuthController(GenieDbContext db, IPasswordHasher passwordHasher, ITokenService tokenService)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
    }

    /// <summary>
    /// 注册（邮箱+密码+昵称，暂不做邮箱验证码）
    /// </summary>
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register([FromBody] RegisterRequest request)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        // 检查邮箱是否已注册
        var exists = await _db.Users.AnyAsync(u => u.Email == normalizedEmail);
        if (exists)
        {
            return BadRequest(new { message = "该邮箱已注册" });
        }

        // 创建用户
        var user = new User
        {
            Email = normalizedEmail,
            PasswordHash = _passwordHasher.Hash(request.Password),
            Nickname = request.Nickname
        };

        _db.Users.Add(user);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (IsEmailUniqueViolation(exception))
        {
            // 并发注册同邮箱时唯一索引兜底，避免 500；其余写库异常交给全局中间件，避免误报为"邮箱已注册"。
            return BadRequest(new { message = "该邮箱已注册" });
        }

        // 直接生成 token 返回（假实现：跳过邮箱验证）
        var token = _tokenService.GenerateToken(user.Id, user.Email, user.Role);

        return Ok(new AuthResponse
        {
            Token = token,
            UserId = user.Id,
            Email = user.Email,
            Nickname = user.Nickname,
            Role = user.Role
        });
    }

    /// <summary>
    /// 仅识别 Email 唯一索引冲突（SQLITE_CONSTRAINT），避免把其他写库错误误报为邮箱重复。
    /// </summary>
    private static bool IsEmailUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "IX_Users_Email" }
        || exception.InnerException is SqliteException { SqliteErrorCode: 19 } sqlite
        && sqlite.Message.Contains("Users.Email", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 登录
    /// </summary>
    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email == normalizedEmail);
        if (user == null)
        {
            return Unauthorized(new { message = "邮箱或密码错误" });
        }

        // 验证密码
        if (!_passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            return Unauthorized(new { message = "邮箱或密码错误" });
        }

        var token = _tokenService.GenerateToken(user.Id, user.Email, user.Role);

        return Ok(new AuthResponse
        {
            Token = token,
            UserId = user.Id,
            Email = user.Email,
            Nickname = user.Nickname,
            Role = user.Role
        });
    }
}
