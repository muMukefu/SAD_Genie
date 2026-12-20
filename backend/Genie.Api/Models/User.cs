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
    /// 登录邮箱（唯一）。当前阶段不限制邮箱域名。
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
    /// 可选学号，后续校园身份认证时使用。
    /// </summary>
    [MaxLength(50)]
    public string? StudentId { get; set; }

    public IdentityStatus IdentityStatus { get; set; } = IdentityStatus.Unverified;

    /// <summary>
    /// 角色（C11）。默认学生；管理员由启动引导从配置白名单提升，不开放注册。
    /// </summary>
    public UserRole Role { get; set; } = UserRole.Student;
    public bool IsMuted { get; set; }
    public string? MuteReason { get; set; }

    /// <summary>
    /// 是否关闭 AI 兜底（NFR-AI4）
    /// </summary>
    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AIDisabled { get => !AiReplyDefaultEnabled; set => AiReplyDefaultEnabled = !value; }

    public bool AiReplyDefaultEnabled { get; set; } = true;
    public int AiReplyDelayMinutes { get; set; } = 30;
    public AiProvider AiProvider { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? AiApiKeyCipher { get; set; }
    public string? AiBaseUrl { get; set; }
    public string? AiModel { get; set; }
    public int AiDailyQuotaUsed { get; set; }
    public DateOnly? AiDailyQuotaDate { get; set; }

    /// <summary>
    /// 是否启用免打扰时段（默认关闭，避免影响既有用户）。
    /// </summary>
    public bool QuietHoursEnabled { get; set; } = false;

    /// <summary>
    /// 免打扰开始时间（当日分钟数，0～1439，默认 22:00）。
    /// </summary>
    public int QuietHoursStartMinute { get; set; } = 22 * 60;

    /// <summary>
    /// 免打扰结束时间（当日分钟数，0～1439，默认 06:00）。可早于开始时间，表示跨午夜。
    /// </summary>
    public int QuietHoursEndMinute { get; set; } = 6 * 60;

    /// <summary>
    /// 用户本地时区相对 UTC 的偏移分钟数，用于解释免打扰时段（默认 480 即 +08:00）。
    /// </summary>
    public bool InAppRemindersEnabled { get; set; } = true;
    public bool LocalNotificationsEnabled { get; set; } = true;
    public bool ClassRemindersEnabled { get; set; }
    public string? ReminderAcademicYear { get; set; }
    public string? ReminderSemester { get; set; }
    public DateOnly? FirstWeekMonday { get; set; }
    public int ClassReminderOffsetMinutes { get; set; } = 15;
    public ReminderChannel ClassReminderChannel { get; set; } = ReminderChannel.InApp;

    public int TimezoneOffsetMinutes { get; set; } = 480;
    /// <summary>用户在个人中心设置的考试周状态，用于缩短 Genie 自动触发间隔。</summary>
    public bool IsExamWeek { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    // 导航属性
    public ICollection<Enrollment> Enrollments { get; set; } = new List<Enrollment>();
    public ICollection<Todo> OwnedEvents { get; set; } = new List<Todo>();
    public ICollection<Todo> CreatedEvents { get; set; } = new List<Todo>();
    public ICollection<EventSubscription> EventSubscriptions { get; set; } = new List<EventSubscription>();
    public ICollection<ReminderRule> ReminderRules { get; set; } = new List<ReminderRule>();
    public ICollection<ReminderDelivery> ReminderDeliveries { get; set; } = new List<ReminderDelivery>();
    public ICollection<Post> Posts { get; set; } = new List<Post>();
    public ICollection<Comment> Comments { get; set; } = new List<Comment>();
    public ICollection<ImportHistory> ImportHistories { get; set; } = new List<ImportHistory>();
    public ICollection<QueryLog> QueryLogs { get; set; } = new List<QueryLog>();
}
