import type {
  CourseStatus,
  EventScope,
  GenieAnswerType,
  GenieIntent,
  ImportStatus,
  PostZone,
  ReminderChannel,
  ReminderDeliveryStatus,
  ReviewStatus,
  TodoPriority,
  TodoStatus,
  TodoType,
} from '../../api/types';

export const COURSE_STATUS_LABELS: Record<CourseStatus, string> = {
  Pending: '待确认',
  Confirmed: '已确认',
};

export const IMPORT_STATUS_LABELS: Record<ImportStatus, string> = {
  Success: '成功',
  Failed: '失败',
  Partial: '部分成功',
};

export const TODO_TYPE_LABELS: Record<TodoType, string> = {
  Assignment: '作业',
  Exam: '考试',
  Lecture: '讲座',
  Defense: '答辩',
  Custom: '自定义',
};

export const TODO_SCOPE_LABELS: Record<EventScope, string> = {
  Personal: '个人',
  Course: '课程',
  Campus: '校园',
};

export const TODO_PRIORITY_LABELS: Record<TodoPriority, string> = {
  Low: '低',
  Medium: '中',
  High: '高',
};

export const TODO_STATUS_LABELS: Record<TodoStatus, string> = {
  Draft: '草稿',
  Published: '已发布',
  Completed: '已完成',
  Cancelled: '已取消',
};

export const ZONE_LABELS: Record<PostZone, string> = {
  Casual: '学习分享',
  QnA: '问题讨论',
};

export const REMINDER_CHANNEL_LABELS: Record<ReminderChannel, string> = {
  LocalNotification: '浏览器通知',
  Push: '离线推送（未接入）',
  InApp: '站内提醒',
};

export const REMINDER_STATUS_LABELS: Record<ReminderDeliveryStatus, string> = {
  Pending: '待触发',
  Scheduled: '已排期',
  Triggered: '已触发',
  Failed: '失败',
  Cancelled: '已取消',
};

export const REVIEW_STATUS_LABELS: Record<ReviewStatus, string> = {
  None: '正常',
  Pending: '待复核',
  Passed: '复核通过',
  Rejected: '复核驳回',
};

export const GENIE_ANSWER_TYPE_LABELS: Record<GenieAnswerType, string> = {
  Structured: '事实查询',
  Concept: '概念建议',
  General: '通用回答',
  Refused: '无法回答',
};

export const GENIE_INTENT_LABELS: Record<GenieIntent, string> = {
  NextClass: '下一节课',
  UpcomingDDL: '待办查询',
  ExamQuery: '考试查询',
  LectureQuery: '讲座查询',
  LocationQuery: '地点查询',
  ScheduleChangeQuery: '调课查询',
  ConceptQuery: '概念问答',
  MyPostCountQuery: '我的发帖',
  Unknown: '未识别',
};

export const TODO_TYPE_OPTIONS = Object.entries(TODO_TYPE_LABELS) as [TodoType, string][];
export const TODO_STATUS_OPTIONS = Object.entries(TODO_STATUS_LABELS) as [TodoStatus, string][];
export const TODO_PRIORITY_OPTIONS = Object.entries(TODO_PRIORITY_LABELS) as [TodoPriority, string][];
export const REMINDER_CHANNEL_OPTIONS = Object.entries(REMINDER_CHANNEL_LABELS) as [ReminderChannel, string][];
