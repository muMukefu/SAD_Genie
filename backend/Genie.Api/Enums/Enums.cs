namespace Genie.Api.Enums;

/// <summary>
/// 课程确认状态（BR1：Pending 不触发提醒、不生成板块）
/// </summary>
public enum CourseStatus
{
    Pending = 0,    // 待确认
    Confirmed = 1   // 已确认
}

/// <summary>
/// 课程数据来源（BR2：Manual 优先于 ICS）
/// </summary>
public enum CourseSource
{
    Manual = 0, // 手动录入
    ICS = 1     // ICS 导入
}

/// <summary>
/// 帖子分区
/// </summary>
public enum PostZone
{
    QnA = 0,     // 学习问答（Genie 唯一可作用分区）
    Casual = 1   // 闲聊分享
}

/// <summary>
/// AI 回答级别
/// </summary>
public enum AILevel
{
    L1_Rule = 0,   // L1 规则兜底
    L2_Model = 1   // L2 大模型
}

/// <summary>
/// 提醒类型
/// </summary>
public enum ReminderType
{
    Class = 0,  // 上课提醒
    DDL = 1     // DDL 截止提醒
}

/// <summary>
/// 提醒状态
/// </summary>
public enum ReminderStatus
{
    Pending = 0,    // 待触发
    Triggered = 1,  // 已触发
    Failed = 2      // 触发失败
}

/// <summary>
/// ICS 导入结果
/// </summary>
public enum ImportStatus
{
    Success = 0,  // 全部成功
    Failed = 1,   // 全部失败
    Partial = 2   // 部分成功
}

/// <summary>
/// 用户身份状态。当前阶段不强制校园邮箱，预留后续校园身份认证能力。
/// </summary>
public enum IdentityStatus
{
    Unverified = 0,
    InviteVerified = 1,
    CampusVerified = 2
}

public enum EnrollmentStatus
{
    Pending = 0,
    Active = 1,
    Archived = 2
}

public enum EnrollmentSource
{
    Manual = 0,
    ICS = 1,
    Urp = 2
}

public enum WeekPattern
{
    Every = 0,
    Odd = 1,
    Even = 2,
    Custom = 3
}

public enum CampusEventType
{
    Assignment = 0,
    Exam = 1,
    Lecture = 2,
    ClassChange = 3,
    PersonalTask = 4
}

public enum EventScope
{
    Personal = 0,
    Course = 1,
    Campus = 2
}

public enum CampusEventStatus
{
    Draft = 0,
    Published = 1,
    Completed = 2,
    Cancelled = 3
}

public enum EventSourceType
{
    Manual = 0,
    SchoolSystem = 1,
    CourseStaff = 2,
    Community = 3,
    Imported = 4
}

public enum EventSubscriptionStatus
{
    Active = 0,
    Cancelled = 1
}

public enum ReminderChannel
{
    LocalNotification = 0,
    Push = 1,
    InApp = 2
}

public enum ReminderDeliveryStatus
{
    Pending = 0,
    Scheduled = 1,
    Triggered = 2,
    Failed = 3,
    Cancelled = 4
}

/// <summary>
/// Genie 问题意图（通道一：结构化检索的首批意图）。
/// </summary>
public enum GenieIntent
{
    NextClass = 0,
    UpcomingDDL = 1,
    ExamQuery = 2,
    LectureQuery = 3,
    LocationQuery = 4,
    ScheduleChangeQuery = 5,
    ConceptQuery = 6,
    Unknown = 7
}

/// <summary>
/// Genie 回答类型。
/// </summary>
public enum GenieAnswerType
{
    Structured = 0,  // 数据库检索 + 固定模板
    Concept = 1,     // 概念问答（RAG 通道，后续步骤）
    Refused = 2      // 无法回答/拒答
}
