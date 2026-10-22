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
