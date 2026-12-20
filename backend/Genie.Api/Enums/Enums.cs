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
/// 提醒类型（design：课前提醒 + 待办提醒；原 DDL 已升级为通用待办 Todo，见 §3.1/R12）。
/// </summary>
public enum ReminderType
{
    Class = 0,  // 上课提醒
    Todo = 1    // 待办截止提醒（原 DDL）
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

/// <summary>
/// 待办类型（design §3.1/R12：assignment/exam/defense/lecture/custom）。
/// 已严格对齐 design，移除原 ClassChange（调课）与 PersonalTask（个人任务）。
/// </summary>
public enum TodoType
{
    Assignment = 0,
    Exam = 1,
    Lecture = 2,
    Defense = 3,
    Custom = 4
}

/// <summary>
/// 待办优先级（design §3.1：low/medium/high）。
/// </summary>
public enum TodoPriority
{
    Low = 0,
    Medium = 1,
    High = 2
}

public enum EventScope
{
    Personal = 0,
    Course = 1,
    Campus = 2
}

public enum TodoStatus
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
    Unknown = 7,
    // 个人数据类问题（如“我发多少帖子了”），本地统计回答。
    MyPostCountQuery = 8
}

/// <summary>
/// Genie 回答类型。
/// </summary>
public enum GenieAnswerType
{
    Structured = 0,  // 数据库检索 + 固定模板
    Concept = 1,     // 概念问答（RAG 通道，后续步骤）
    Refused = 2,     // 无法回答/拒答
    General = 3      // 超出已接入数据范围时的模型通用回答
}

/// <summary>
/// AI 回答复核状态（R11：负反馈按置信度分级后进人工复核队列）。
/// </summary>
public enum ReviewStatus
{
    None = 0,      // 未进复核（人工评论 / 未被举报的 AI 回答）
    Pending = 1,   // 待复核
    Passed = 2,    // 复核通过（恢复可见并加权索引）
    Rejected = 3   // 复核驳回（删除并记为负样本）
}

/// <summary>
/// 用户角色（C11）。管理员仅能通过复核接口处理被举报后进队列的 AI 回答，
/// 不具备随意删除他人帖子/评论的权限。
/// </summary>
public enum UserRole
{
    Student = 0,
    Admin = 1
}
