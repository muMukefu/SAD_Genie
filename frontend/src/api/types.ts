// 与后端 DTO 对齐的类型定义。枚举一律使用字符串形式（后端已配置 JsonStringEnumConverter）。

export type TodoType = 'Assignment' | 'Exam' | 'Lecture' | 'Defense' | 'Custom';
export type EventScope = 'Personal' | 'Course' | 'Campus';
export type TodoPriority = 'Low' | 'Medium' | 'High';
export type TodoStatus = 'Draft' | 'Published' | 'Completed' | 'Cancelled';
export type EventSourceType = 'Manual' | 'SchoolSystem' | 'CourseStaff' | 'Community' | 'Imported';
export type PostZone = 'QnA' | 'Casual';
export type ReviewStatus = 'None' | 'Pending' | 'Passed' | 'Rejected';
export type AuthorType = 'Human' | 'Ai' | 'Guidance' | 'System';
export type CourseStatus = 'Pending' | 'Confirmed';
export type WeekPattern = 'Every' | 'Odd' | 'Even' | 'Custom';
export type ImportStatus = 'Success' | 'Failed' | 'Partial';
export type GenieAnswerType = 'Structured' | 'Concept' | 'General' | 'Refused';
export type GenieIntent =
  | 'NextClass'
  | 'UpcomingDDL'
  | 'ExamQuery'
  | 'LectureQuery'
  | 'LocationQuery'
  | 'ScheduleChangeQuery'
  | 'ConceptQuery'
  | 'MyPostCountQuery'
  | 'Unknown';
export type ReminderChannel = 'LocalNotification' | 'Push' | 'InApp';
export type ReminderDeliveryStatus = 'Pending' | 'Scheduled' | 'Triggered' | 'Failed' | 'Cancelled';

export interface AuthResponse {
  /** 兼容旧版登录响应和已保存的会话。 */
  role?: 'Student' | 'Admin';
  token: string;
  userId: string;
  email: string;
  nickname: string;
}

export interface CourseResponse {
  enrollmentId?: string;
  revision?: number;
  scheduleRevision?: number;
  linkedTodos?: string[];
  officialName?: string;
  officialTeacher?: string | null;
  scheduledTeachers?: string | null;
  id: string;
  name: string;
  code: string | null;
  teacher: string | null;
  academicYear: string;
  semester: string;
  status: CourseStatus;
  boardId: string;
}

export interface CourseScheduleResponse {
  id: string;
  teacher?: string | null;
  dayOfWeek: number;
  startPeriod: number;
  endPeriod: number;
  startWeek: number;
  endWeek: number;
  weekPattern: WeekPattern;
  customWeeks: string | null;
  classroom: string | null;
}

export interface TodoResponse {
  linkedEnrollmentId?: string | null;
  id: string;
  type: TodoType;
  scope: EventScope;
  title: string;
  description: string | null;
  startTime: string | null;
  endTime: string | null;
  dueTime: string | null;
  location: string | null;
  priority: TodoPriority;
  status: TodoStatus;
  sourceType: EventSourceType;
  sourceUrl: string | null;
  lastVerifiedAt: string | null;
  courseOfferingId: string | null;
  courseName: string | null;
  isSubscribed: boolean;
  updatedAt: string;
}

export interface NextClassResponse {
  courseOfferingId: string;
  courseName: string;
  dayOfWeek: number;
  startPeriod: number;
  endPeriod: number;
  classroom: string | null;
  note: string;
}

export interface HomeTimelineResponse {
  today: TodoResponse[];
  upcoming: TodoResponse[];
  nextClass: NextClassResponse | null;
}

export interface LikeResponse {
  liked: boolean;
  likeCount: number;
}

export interface ReminderSettings {
  inAppRemindersEnabled?: boolean;
  localNotificationsEnabled?: boolean;
  classRemindersEnabled?: boolean;
  reminderAcademicYear?: string | null;
  reminderSemester?: string | null;
  firstWeekMonday?: string | null;
  classReminderOffsetMinutes?: number;
  classReminderChannel?: ReminderChannel;
  quietHoursEnabled: boolean;
  quietHoursStartHour: number;
  quietHoursStartMinute: number;
  quietHoursEndHour: number;
  quietHoursEndMinute: number;
}

export interface FavoriteResponse {
  favorited: boolean;
  favoriteCount: number;
}

export interface CourseTag { id: string; name: string; code: string }

export interface PostResponse {
  isPinned?: boolean;
  isFeatured?: boolean;
  tags?: CourseTag[];
  favoriteCount: number;
  favoritedByMe: boolean;
  authorId: string;
  likeCount: number;
  likedByMe: boolean;
  id: string;
  boardId: string | null;
  title: string;
  content: string;
  zone: PostZone;
  teachingWeek: number | null;
  replyCount: number;
  authorNickname: string;
  createdAt: string;
}

export interface PostsPageResponse {
  items: PostResponse[];
  total: number;
  page: number;
  pageSize: number;
}

export interface CommentResponse {
  parentCommentId?: string | null;
  replyToCommentId?: string | null;
  replyToNickname?: string | null;
  isDeleted?: boolean;
  authorId: string | null;
  isGenieGuidance?: boolean;
  feedbackSubmitted: boolean;
  id: string;
  authorNickname: string | null;
  authorType?: AuthorType;
  aiModelName?: string | null;
  isAIAnswer: boolean;
  confidence: number | null;
  reviewStatus: ReviewStatus;
  content: string;
  createdAt: string;
}

export interface PostDetailResponse {
  post: PostResponse;
  comments: CommentResponse[];
}

export interface GenieAnswerSource {
  label: string;
  sourceUrl: string | null;
  lastVerifiedAt: string | null;
  verified: boolean;
}

export interface GenieQueryResponse {
  logId: string;
  answerType: GenieAnswerType;
  intent: GenieIntent;
  answer: string;
  eventId: string | null;
  sources: GenieAnswerSource[];
  hasUnverifiedSource: boolean;
  confidence: number | null;
  responseTimeMs: number;
}

export interface ReminderDeliveryResponse {
  kind?: 'Todo' | 'Class';
  courseOfferingId?: string | null;
  classStartTime?: string | null;
  id: string;
  eventId: string;
  eventTitle: string;
  type: TodoType;
  channel: ReminderChannel;
  scheduledTime: string;
  status: ReminderDeliveryStatus;
}

export interface ReminderRuleResponse {
  id: string;
  type: TodoType;
  offsetMinutes: number;
  channel: ReminderChannel;
  enabled: boolean;
  respectQuietHours: boolean;
}

export interface ReminderRuleItem {
  offsetMinutes: number;
  channel: ReminderChannel;
}

export interface CreateCoursePayload {
  schedules: WeekScheduleInput[];
  firstWeekMonday?: string | null;
  name: string;
  code?: string | null;
  teacher?: string | null;
  academicYear: string;
  semester: string;
}

export interface UpdateCoursePayload {
  displayName?: string | null;
  teacherNote?: string | null;
}

export interface IcsScheduleDraft {
  teacher?: string | null;
  dayOfWeek: number;
  startPeriod: number;
  endPeriod: number;
  startWeek: number;
  endWeek: number;
  weekPattern: WeekPattern;
  customWeeks: string | null;
  classroom: string | null;
}

export type WeekScheduleInput = Omit<CourseScheduleResponse, 'id'>;

export interface IcsCourseDraft {
  name: string;
  code: string | null;
  teacher: string | null;
  academicYear: string;
  semester: string;
  schedules: IcsScheduleDraft[];
  conflicts: string[];
}

export interface IcsImportPreviewResponse {
  token?: string;
  source: string;
  academicYear: string;
  semester: string;
  firstWeekMonday: string | null;
  courses: IcsCourseDraft[];
  conflictsCount: number;
}

export interface IcsImportConfirmResponse {
  importedCount: number;
  courses: CourseResponse[];
}

export interface UrpTermOption {
  calendarId: number;
  name: string;
  year: number;
  term: number;
  isCurrent: boolean;
}

export interface ImportHistoryItem {
  id: string;
  source: string;
  status: ImportStatus;
  detail: string | null;
  importedCount: number;
  createdAt: string;
}

export interface TodoPayload {
  linkedEnrollmentId?: string | null;
  type: TodoType;
  scope: EventScope;
  title: string;
  description?: string | null;
  startTime?: string | null;
  endTime?: string | null;
  dueTime?: string | null;
  location?: string | null;
  priority: TodoPriority;
  courseOfferingId?: string | null;
  sourceType: EventSourceType;
  sourceUrl?: string | null;
  status?: TodoStatus;
}

export interface CreatePostPayload {
  courseIds?: string[];
  title: string;
  content: string;
  zone: PostZone;
  teachingWeek?: number | null;
}
