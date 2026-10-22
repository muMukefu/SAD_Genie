using System.ComponentModel.DataAnnotations;
using Genie.Api.Enums;

namespace Genie.Api.Models;

/// <summary>
/// 用户
/// </summary>
public class User
{
    [Key]
    public Guid Id { get; set; }

    /// <summary>
    /// 校园邮箱（唯一）
    /// </summary>
    [Required]
    [MaxLength(100)]
    public string Email { get; set; } = string.Empty;

    /// <summary>
    /// 加盐哈希密码（NFR-S1）
    /// </summary>
    [Required]
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>
    /// 昵称
    /// </summary>
    [Required]
    [MaxLength(50)]
    public string Nickname { get; set; } = string.Empty;

    /// <summary>
    /// 邮箱是否已验证
    /// </summary>
    public bool EmailConfirmed { get; set; } = false;

    /// <summary>
    /// 是否关闭 AI 兜底（NFR-AI4）
    /// </summary>
    public bool AIDisabled { get; set; } = false;

    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime UpdatedAt { get; set; } = DateTime.Now;

    // 导航属性
    public ICollection<Course> Courses { get; set; } = new List<Course>();
    public ICollection<Post> Posts { get; set; } = new List<Post>();
    public ICollection<Comment> Comments { get; set; } = new List<Comment>();
    public ICollection<ReminderLog> ReminderLogs { get; set; } = new List<ReminderLog>();
    public ICollection<ImportHistory> ImportHistories { get; set; } = new List<ImportHistory>();
}
