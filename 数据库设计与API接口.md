# 一济通 — 数据库设计与 API 接口清单

> **v1.6 · 2026-12-27**　项目更名“一济通”；仓库/命名空间仍保留 Genie。基线 `ce51fb7`，新增 [公共论坛一期](docs/public-forum-phase1.md)。
> [SRS v1.3](docs/SRS_extracted.md) · [系统设计](docs/Assignment2_Design.md) · [Issue #32](https://github.com/muMukefu/SAD_Genie/issues/32)
> §1.1 与 §3.2 中的旧共享排课说明用于迁移对照。个人排课见 §1.1.1 和 §3.2.1，论坛以 §3.6 为准。
>
> **实现状态图例**：
> - ✅ **已实现** — 代码已完成，前端可直接对接
> - ◐ **部分实现** — 有接口但未覆盖全部 design 能力
> - ✗ **未实现** — design 要求但代码尚未完成，列入分工候选

---

## 快速启动（后端）

### 日常启动（数据库已存在）

```powershell
cd backend\Genie.Api
dotnet run
```

默认监听 `http://localhost:5220`（见 `Properties/launchSettings.json`）。需换端口时加 `--urls`，例如 `dotnet run --urls "http://localhost:5080"`。

### 首次启动 / 拉取新迁移后

开发环境启动时会自动升级 SQLite 库。先按[备份说明](backend/db/README.md#学习交流区迁移-52)保存旧库，再显式迁移 `genie.db`：

```powershell
cd backend\Genie.Api
dotnet tool restore                          # 恢复本地 dotnet-ef 工具（见 backend/dotnet-tools.json）
dotnet ef database update --context GenieDbContext    # 应用迁移，生成/更新 SQLite 库
dotnet run
```

启动后：
- **Swagger UI**（接口调试，带 Authorize 按钮）：`http://localhost:5220/swagger`
- 健康检查：`http://localhost:5220/health`
- 定时任务面板（仅开发环境）：`http://localhost:5220/hangfire`

运行测试：

```powershell
cd backend
dotnet test
```

> 数据库文件 `backend/Genie.Api/genie.db` 已被 `.gitignore` 忽略，不会随仓库提交；切换 PostgreSQL 后连接串在 `appsettings.json`。

---

## 通用约定

- **Base URL**：`/api`（本地开发 `http://localhost:5220/api`）
- **认证**：除 `/api/auth/*` 外，所有接口需在请求头携带 `Authorization: Bearer <JWT>`。Swagger UI 已配置 Authorize 按钮。
- **响应格式**：成功直接返回数据对象（ASP.NET Core 序列化）；失败返回 RFC 7807 `ProblemDetails`（含 `status` / `title` / `detail`）。**无**统一 `{code,message,data}` 包裹。
- **枚举**：配置了 `JsonStringEnumConverter`，所有枚举字段以**字符串**形式收发（如 `"type": "Exam"`、`"priority": "High"`），不要传数字。
- **时间**：所有时间字段为 `DateTimeOffset`（ISO 8601，带时区），如 `2026-11-20T10:00:00+08:00`。
- **分页**：列表接口返回 `{ items, total, page, pageSize }` 结构（论坛帖子），其余列表直接返回数组。

---

## 一、数据库 ER 设计

当前 [GenieDbContext](backend/Genie.Api/Data/GenieDbContext.cs) 声明 19 个 DbSet。以下 ER 图聚焦课程相关实体。

### 1.1 用户与课程

**历史结构**　排课直接属于公共课程。即使选课关系按用户分开，两个成员仍会读取和修改同一组排课。课程编辑还会同步重命名板块。

```mermaid
erDiagram
    User ||--o{ Enrollment : enrolls
    CourseOffering ||--o{ Enrollment : has
    CourseOffering ||--o{ CourseSchedule : shares
    CourseOffering ||--o| CourseBoard : hosts
    CourseSchedule ||--o{ ClassReminderDelivery : triggers
    User ||--o{ ClassReminderDelivery : receives
    User ||--o{ TermCalendar : owns
```

#### User（用户）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| Email | string | 登录邮箱（唯一） |
| Nickname | string | 昵称 |
| AvatarUrl | string? | 头像 |
| PasswordHash | string | BCrypt 哈希 |
| IdentityStatus | enum | Unverified / InviteVerified / CampusVerified |
| Role | enum | Student / Admin，默认 Student。系统级角色，单值；Admin 为附加权限（不剥夺学生功能），首个管理员由启动时读取 `Admin:Emails` 白名单引导 |
| IsMuted | bool | 是否被管理员禁言（默认 false）；禁言只限制发帖与评论，不影响登录与阅读 |
| MuteReason | string? | 禁言原因，由管理员填写 1–300 字，解除禁言时清空 |
| QuietHoursEnabled | bool | 是否启用免打扰时段（默认关闭） |
| QuietHoursStartMinute | int | 免打扰开始（当日分钟数 0-1439，默认 1320=22:00） |
| QuietHoursEndMinute | int | 免打扰结束（当日分钟数 0-1439，默认 360=06:00；可早于开始，表示跨午夜） |
| TimezoneOffsetMinutes | int | 本地时区相对 UTC 的偏移分钟数（默认 480=+08:00，服务端固定，不暴露给接口） |
| AiProvider / AiBaseUrl / AiModel | enum / string? / string? | 问答与搜索摘要共用模型来源，密钥加密保存在 AiApiKeyCipher |
| CreatedAt | DateTimeOffset | 注册时间 |

#### CourseOffering（课程开课，原 Course）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| Name | string | 课程名 |
| Code | string? | 课程代码 |
| Teacher | string? | 授课教师 |
| AcademicYear | string | 学年，如 `2026-2027` |
| Semester | string | 学期，如 `1` / `2` |
| Status | enum | Pending / Confirmed（BR1：Pending 不触发提醒、不生板块） |
| CreatedAt / UpdatedAt | DateTimeOffset | 创建和更新时间 |

来源在 `Enrollment.Source`。板块通过 `CourseBoard.CourseOfferingId` 唯一关联。返回值中的 `BoardId` 为查询结果。当前课程表无 `OwnerUserId` 字段。

#### CourseSchedule（课表，固定重复日程，与 Todo 分离）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| CourseOfferingId | Guid | 外键 |
| DayOfWeek | int | 星期几（1-7） |
| StartPeriod / EndPeriod | int | 节次（1-20） |
| StartWeek / EndWeek | int | 周次（1-30） |
| WeekPattern | enum | Every / Odd / Even / Custom |
| CustomWeeks | string? | Custom 时逗号分隔的周次 |
| Classroom | string? | 教室 |

#### Enrollment（选课关系）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| UserId | Guid | 外键 |
| CourseOfferingId | Guid | 外键 |
| Status | enum | Pending / Active / Archived |
| Source | enum | Manual / ICS / Urp |
| CreatedAt | DateTimeOffset | 选课时间 |

<a id="isolation-model"></a>

#### 1.1.1 个人排课目标 ER 图（#32，待审）

```mermaid
erDiagram
    User ||--o{ Enrollment : owns
    CourseOffering ||--o{ Enrollment : groups
    Enrollment ||--o{ CourseSchedule : owns
    Enrollment ||--o| ImportSnapshot : tracks
    CourseOffering ||--o| CourseBoard : hosts
    CourseBoard ||--o{ Post : contains
    CourseOffering ||--o{ OfficialSlot : defines
    CourseOffering o|--o{ Todo : publishes
    Enrollment o|--o{ Todo : links
    CourseOffering {
        guid Id PK
        string Code UK
        string Name
        string Teacher
    }
    OfficialSlot {
        guid Id PK
        guid CourseOfferingId FK
        int Week
        int DayOfWeek
        int StartPeriod
        int EndPeriod
        string Classroom
    }
    Todo {
        guid LinkedEnrollmentId FK "nullable, personal only"
        guid CourseOfferingId FK "nullable, course scope"
    }
    TermCalendar {
        long ScheduleRevision
    }
    CourseSchedule ||--o{ ClassReminderDelivery : triggers
    User ||--o{ ClassReminderDelivery : receives
    User ||--o{ TermCalendar : owns
    Enrollment {
        guid Id PK
        guid UserId FK
        guid CourseOfferingId FK
        string DisplayName
        string TeacherNote
        bool IsConfirmed
        int Revision
        string Status
    }
    CourseSchedule {
        guid Id PK
        guid EnrollmentId FK
        bool IsDeleted
        int DayOfWeek
        int StartPeriod
        int EndPeriod
        int StartWeek
        int EndWeek
        string WeekPattern
        string CustomWeeks
        string Classroom
    }
    ImportSnapshot {
        guid Id PK
        guid EnrollmentId FK
        string Source
        string SourceKey
        string ConfirmedSlots
    }
```

| 实体 | 目标约束及用途 |
|---|---|
| CourseOffering | `Id` 保留为技术主键。**课程号 `Code` 必填且全局唯一**，去首尾空格、保留前导零，单列唯一索引。同号唯一确定课程名、教师、学年学期及正式上课安排。仅可信教务来源可更新正式资料。`Status` 只管理公共课程生命周期 |
| OfficialSlot | 保存课程号对应的正式课次。按课程、周、星期、起止节次唯一，教室为属性。多人选课引用同一套正式安排，个人调整不回写此表 |
| Enrollment | 保留 `(UserId, CourseOfferingId)` 唯一。退课归档，重新选回时复用关系、版本递增，旧待办不恢复。`DisplayName`、`TeacherNote` 可空，空值回退正式资料。`Status` 管成员资格，`IsConfirmed` 管个人确认，只有 Active 且已确认才生效。`Revision` 管本人选课及排课版本 |
| CourseSchedule | 非空外键 `EnrollmentId` 替代 `CourseOfferingId`。索引为 `(EnrollmentId, DayOfWeek, StartPeriod)`。保留原周次字段，按本人同学期展开校验。失效行标记 `IsDeleted=true`，不参与查询、冲突检测或提醒调度 |
| ImportSnapshot | 每条选课至多一份当前基线，`EnrollmentId` 唯一。`Source` 区分教务与 ICS，`SourceKey` 区分具体日历或来源，使用稳定标识，不存凭据。`ConfirmedSlots` 存上次同步的来源课次 JSON。来源接管时替换基线，审计另存 ImportHistory |
| TermCalendar | `(UserId, AcademicYear, Semester)` 唯一，统一按本人 `FirstWeekMonday` 计算日期。增加 `ScheduleRevision`，初值 0。首次写入按唯一键建行，尚无校历时允许锚点为空，不推算具体日期 |
| ClassReminderDelivery | 收件人必须与排课所属用户相同。排课外键改为 Restrict，保留原唯一键。另按用户、课程、实际开课时间和渠道校验投递唯一性，排课 ID 变化时复用原投递。已发送记录保留，取消失效的待发送及稍后提醒 |
| CourseBoard | 公共课程最多一个板块，仅旧讨论按有效且已确认的成员关系授权。最后一名成员退课也保留板块及帖子 |
| Todo | 新增可空外键 `LinkedEnrollmentId → Enrollment.Id` 并建索引，仅 Personal 可填，所有者必须等于选课用户。空值表示独立待办。Course 范围公共通知仍用 `CourseOfferingId`，两种关联互斥，关联个人课程不改变可见范围 |

**删除边界**　换号、退课、批量退课及完整来源移除课程统一走选课归档事务。以本人 ID、Personal 范围和原 `LinkedEnrollmentId` 限定级联删除。先取消相关待发送提醒，已发送历史保留必要快照并解除对待办的强依赖，再删除命中的个人待办。归档属于状态变更，由服务在事务内执行级联。禁止通过删除公共课程实现换课。同号调课只更新课次及课前提醒。

**迁移与回滚（批准后执行）**

1. 在副本演练，备份课程、选课、排课、板块及提醒，记录行数和外键关系。切换窗口暂停课表写入和提醒调度。
2. 先增加可空关联和个人字段。仅在来源资料可确认归属时建立个人课次，按旧排课 ID 与选课 ID 记录迁移映射，重跑复用同一映射。禁止把共享周次全集复制给每个成员。
3. 无法判断归属的记录单独封存，提示本人重新导入或手动核对。未确认前不显示其他成员的课次、不触发提醒。保留原板块、帖子和历史投递，不能因旧外键的级联删除丢失历史。
4. 校验归属、孤立记录、重复课次及提醒收件人，执行 [T1–T6](docs/Assignment2_Design.md#isolation-tests)。未通过则维持停写，恢复原应用与快照并复核，避免重复投递。通过后切换读写、重建待发送提醒，再恢复服务。
5. 回滚观察期内保留旧映射。确认所有在用排课归属后才收紧非空约束、移除旧外键。恢复写入后若需回滚，先隔离新增变更并逐笔对账，禁止以旧快照覆盖新写入。

### 1.2 待办与看板

#### Todo（待办事项，原 DDL / CampusEvent，design §3.1/R12）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| Type | enum | Assignment / Exam / Lecture / Defense / Custom |
| Scope | enum | Personal / Course / Campus |
| Title | string | 标题 |
| Description | string? | 描述 |
| StartTime / EndTime | DateTimeOffset? | 起止时间（讲座等） |
| DueTime | DateTimeOffset? | 截止时间（作业/考试/答辩） |
| Location | string? | 地点 |
| Priority | enum | Low / Medium / High |
| Status | enum | Draft / Published / Completed / Cancelled |
| CourseOfferingId | Guid? | 关联课程（CourseScope 时必填） |
| SourceType | enum | Manual / SchoolSystem / CourseStaff / Community / Imported |
| SourceUrl | string? | 来源链接 |
| LastVerifiedAt | DateTimeOffset? | 最近核验时间 |
| CreatedByUserId | Guid | 创建者 |

#### EventSubscription（待办订阅）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| EventId (TodoId) | Guid | 外键 |
| UserId | Guid | 订阅者 |
| Status | enum | Active / Cancelled |

#### CourseBoard（课程看板）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| CourseOfferingId | Guid | 关联课程 |
| Name | string | 看板名 |

#### Post（帖子）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| BoardId | Guid? | 新帖为 null，全站登录可见。旧帖保留板块外键，限定原受众 |
| AuthorId | Guid | 作者 |
| Title / Content | string | 标题/正文 |
| Zone | enum | QnA（问题讨论） / Casual（学习分享） |
| TeachingWeek | int? | 教学周（1-30） |
| CreatedAt | DateTime | 发布时间 |

#### PostCourseTag（课程标签关联）

| 字段 | 类型 | 约束 |
|---|---|---|
| PostId | Guid | 帖子外键，删帖时级联清除 |
| CourseOfferingId | Guid | 公共课程外键，禁止级联删除帖子 |
| CreatedAt | DateTime | 关联创建时间 |

联合主键为 `(PostId, CourseOfferingId)`，反向索引为 `(CourseOfferingId, PostId)`。迁移 `20261215142358_PublicForum` 按原板块回填课程标签，不清空旧帖 BoardId。原有评论、点赞和收藏保留。旧结构无法容纳无板块帖子，禁止直接降级。

#### 社区增强（迁移 20261215143952_Community）

| 表 | 字段与约束 | 用途 |
|---|---|---|
| CourseFollows | UserId 和 CourseOfferingId 两个 Guid 外键联合主键，CreatedAt 为 UTC 时间 | 主动关注，与 Enrollment 无依赖 |
| PostHighlights | PostId 为 Guid 主外键，IsPinned、IsFeatured 为布尔值 | 缺行表示两个标记均关闭，删帖级联清除 |
| ForumActivities | Id 为 Guid 主键，ActorId、PostId 为必填外键，CommentId、RecipientId 可空，CreatedAt 与可空 ReadAt 使用 UTC | CommentId 为空表示点赞。旧记录的 RecipientId 为空时归帖主。公开帖回复分别通知帖主和直接被回复者，去重并排除操作者，每人独立已读。删评清除该评论的所有消息，保留子回复消息。索引为 (PostId, ReadAt, CreatedAt) 和 (RecipientId, CreatedAt, Id) |

#### PostLike（帖子点赞）
| 字段 | 类型 | 说明 |
|---|---|---|
| UserId / PostId | Guid | 联合主键，同一用户对同一帖子只存一条（幂等：已存在再点 = 取消） |
| CreatedAt | DateTimeOffset | 点赞时间 |

#### Comment（学习交流区评论）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| PostId | Guid | 外键 |
| AuthorId | Guid? | 用户 ID，系统消息可为空 |
| ParentId / ReplyToCommentId | Guid? | 根评论两项为空。回复分别记录根评论与直接回复目标，最多两层 |
| IsDeleted | bool | 作者自删和管理员删评均保留楼层及子回复。详情显示删除占位，楼层计数包含占位。我的评论和后台内容列表排除已删项，举报证据单独保留 |
| Content | string | 内容 |
| AuthorType | enum | Human (0) 或 System (3) |
| IsHidden | bool | 评论是否隐藏 |
| CreatedAt | DateTime | 时间 |

#### 论坛治理（迁移 20261219191516_ForumModeration）

`User` 增加 `IsMuted`（bool，默认 false）与 `MuteReason`（string?）；禁言只限制发帖与评论，不影响登录与阅读。

ForumReport（举报）

| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| ReporterId | Guid | 举报人 |
| PostId / CommentId | Guid / Guid? | 被举报的帖子与评论；CommentId 为空表示举报整帖 |
| AuthorId | Guid | 被举报内容的作者 |
| PostTitle / Content | string | 举报时的内容快照，原帖删除后仍可追溯 |
| Reason | string | 1–300 字举报原因 |
| State | enum | Pending / Dismissed / Removed / Withdrawn（作者自行删除时置 Withdrawn） |
| CreatedUtc / ResolvedUtc / ResolvedBy / Resolution | — | 提交时间、处理时间、处理人与处理结果 |

同一举报人对同一对象只保留一条开启中的记录：`(ReporterId, PostId)` 与 `(ReporterId, CommentId)` 各自唯一，按 CommentId 是否为空分两个条件唯一索引。

AdminAction（管理操作日志）

| 字段 | 类型 | 说明 |
|---|---|---|
| Id | long | 自增主键 |
| ActorId | Guid | 操作人 |
| Action | string | 删除帖子、删除评论、禁言、设为管理员等操作 |
| TargetId / Target | Guid / string | 被操作对象 ID 与名称 |
| Reason | string? | 操作原因 |
| CreatedUtc | DateTime | 时间 |

### 1.3 提醒与 Genie

#### ReminderRule（提醒规则）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| UserId | Guid | 外键 |
| Type | enum | Todo 类型（Assignment / Exam / Defense / Lecture / Custom） |
| OffsetMinutes | int | 提前分钟数 |
| Channel | enum | LocalNotification / Push / InApp |
| Enabled | bool | 是否启用 |
| RespectQuietHours | bool | 是否遵守免打扰 |

#### ReminderDelivery（提醒投递记录）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| EventId (TodoId) | Guid? | 关联待办 |
| UserId | Guid | 接收者 |
| Channel | enum | 投递渠道 |
| ScheduledTime | DateTimeOffset | 计划触发时间 |
| Status | enum | Pending / Scheduled / Triggered / Failed / Cancelled |
| ReminderRuleId | Guid? | 关联规则（系统默认规则为 null） |

#### ImportHistory（ICS 导入历史，BR11 可追溯）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| UserId | Guid | 外键 |
| Source | string | ICS 来源（链接/文件名） |
| Status | enum | Success / Failed / Partial |
| Detail | string? | 失败原因 |
| ImportedCount | int | 成功导入数 |
| CreatedAt | DateTime | 时间 |

#### QueryLog（Genie 查询日志，评测埋点）
| 字段 | 类型 | 说明 |
|---|---|---|
| Id | Guid | 主键 |
| UserId | Guid | 外键 |
| Question | string | 用户问题 |
| Intent | enum | Genie 意图 |
| AnswerType | enum | Structured / Concept / General / Refused |
| WasSuccessful | bool | 是否按预期处理 |
| Confidence | double? | 概念问答置信度（结构化为 null） |
| UsedModel | bool | 是否调用大模型（当前 L1 规则抽取为 false） |
| ResponseTimeMs | int | 耗时 |
| References | string? | 引用来源标签（逗号分隔） |
| UserFeedback | bool? | 用户反馈：点赞/点踩（null 未反馈） |
| CreatedAt | DateTimeOffset | 时间 |

---

## 二、枚举定义

| 枚举 | 取值 | 说明 |
|---|---|---|
| **TodoType** | Assignment / Exam / Lecture / Defense / Custom | 待办类型（design §3.1，已移除 ClassChange / PersonalTask） |
| **TodoPriority** | Low / Medium / High | 待办优先级 |
| **TodoStatus** | Draft / Published / Completed / Cancelled | 待办状态 |
| **EventScope** | Personal / Course / Campus | 待办可见范围 |
| **EventSourceType** | Manual / SchoolSystem / CourseStaff / Community / Imported | 待办来源 |
| **ReminderType** | Class / Todo | 提醒类型（原 DDL 已改为 Todo） |
| **ReminderChannel** | LocalNotification / Push / InApp | 提醒渠道 |
| **ReminderDeliveryStatus** | Pending / Scheduled / Triggered / Failed / Cancelled | 投递状态 |
| **PostZone** | QnA / Casual | 帖子分区 |
| **WeekPattern** | Every / Odd / Even / Custom | 课表周模式 |
| **CourseStatus** | Pending / Confirmed | 课程确认状态 |
| **CourseSource** | Manual / ICS | 课程来源 |
| **EnrollmentStatus** | Pending / Active / Archived | 选课状态 |
| **EnrollmentSource** | Manual / ICS / Urp | 选课来源 |
| **ImportStatus** | Success / Failed / Partial | 导入结果 |
| **IdentityStatus** | Unverified / InviteVerified / CampusVerified | 身份状态 |
| **GenieIntent** | NextClass / UpcomingDDL / ExamQuery / LectureQuery / LocationQuery / ScheduleChangeQuery / ConceptQuery / Unknown | Genie 意图 |
| **GenieAnswerType** | Structured / Concept / General / Refused | 回答类型 |

---

## 三、API 接口清单

### 3.1 认证 `/api/auth`

| 方法 | 路径 | 说明 | 状态 |
|---|---|---|---|
| POST | `/api/auth/register` | 注册（邮箱+密码；当前跳过邮箱验证码，假实现） | ✅ |
| POST | `/api/auth/login` | 登录，返回 JWT；响应含 `role`（Student/Admin），前端据此展示管理员入口 | ✅ |
| POST | `/api/auth/send-code` | 发送邮箱验证码 | ✗ 未实现（当前跳过验证码） |
| POST | `/api/auth/verify-email` | 邮箱验证 | ✗ 未实现 |
| POST | `/api/auth/logout` | 登出（JWT 无状态，前端丢弃即可） | ✗ 未实现 |

### 3.2 课程 `/api/courses`

| 方法 | 路径 | 说明 | 状态 |
|---|---|---|---|
| GET | `/api/courses?search=` | 课程列表（支持关键字搜索） | ✅ |
| POST | `/api/courses` | 新增课程（创建者自动选课；**课程信息与排课 `schedules` 一起提交，排课至少一条**，提交时做全周冲突校验；**学期统一归一为 `1/2/3` 存储**，前端仍显示中文；BR1：初始为 `Pending` 待确认，确认后才生看板/提醒） | ✅ |
| PUT | `/api/courses/{id}` | 更新课程（部分更新，null 字段不改；仅已选课可操作） | ✅ |
| DELETE | `/api/courses/{id}` | 删除/退课：当前用户退课；若退课后无人选则级联清理课程本体 | ✅ |
| POST | `/api/courses/batch-unenroll` | **批量退课**：一次退掉选中的多门课程（导入后可一键清空课表），清理语义与单门退课一致（取消本人提醒、无人选课时级联清理本体）。未选课程跳过、重复 Id 去重；body `{ "courseIds": [guid, ...] }`，返回 `{ requestedCount, distinctCount, deletedCount }` | ✅ |
| POST | `/api/courses/{id}/confirm` | 确认课程（BR1：Pending→Confirmed，生成看板并补发提醒） | ✅ |
| POST | `/api/courses/{id}/enroll` | 选课 | ✅ |
| GET | `/api/courses/{id}/events?type=` | 某课程的待办列表（可按 TodoType 过滤） | ✅ |
| GET | `/api/courses/{id}/schedule` | 课表（CourseSchedule，仅已选课可见） | ✅ |
| GET | `/api/courses/terms/calendar?academicYear=&semester=` | **教学周锚点**：返回该学期「第一教学周周一」，课表只有周次，换算具体日期（首页今日课程 / 课前提醒）必须有它。该值在导入课表时落库；未导入过返回 404 | ✅ |
| POST | `/api/courses/{id}/schedules` | **追加排课**：一次可提交多条，做**全周冲突校验**（与本人已有课表或同批录入项存在共同生效教学周且星期/节次重叠即 400）。body：`{ "schedules": [{ "dayOfWeek":1, "startPeriod":1, "endPeriod":2, "startWeek":1, "endWeek":16, "weekPattern":"Every", "customWeeks":null, "classroom":"A101" }] }`；课程不存在或未选课返回 404 | ✅ |
| PUT | `/api/courses/{id}/schedules/{scheduleId}` | **修改单条排课**（整体覆盖该时间槽），冲突校验排除该条自身；课程/排课不存在或未选课返回 404 | ✅ |
| DELETE | `/api/courses/{id}/schedules/{scheduleId}` | **删除单条排课**；课程/排课不存在或未选课返回 404 | ✅ |
| POST | `/api/courses/import/fetch/terms` | **获取可选学期列表**：学号 + IAM 密码登录后拉取校历列表，返回 `[{calendarId,name,year,term,isCurrent}]` 供前端下拉选择。密码仅内存使用、不落盘 | ✅ |
| POST | `/api/courses/import/fetch` | **一键抓取**（design 功能①主路径）：学号 + IAM 密码登录同济教务系统抓课表，返回草稿预览（不入库）。body 只需 `studentId`/`password`，可选 `termName`（从 `fetch/terms` 下拉选的学期名，后台自动匹配对应数字；不传默认当前学期）。**学期数字 ID（calendarId）对用户完全隐藏，不出现在请求契约里**。密码仅内存使用、会话内存缓存 24h、永不落盘。确认入库走 `import/ics/confirm`（传 `Source="urp"`）；抓取失败可降级到 `import/ics` 文件上传 | ✅ |
| POST | `/api/courses/import/ics` | **预览**：解析 .ics 返回课程草稿（不入库），标注与已有课表的冲突。form 传 `file` 或 `text`，可选 query `academicYear`/`semester`/`firstMonday` | ✅ |
| POST | `/api/courses/import/ics/confirm` | **确认导入**：把（编辑后勾选的）草稿写入 DB，生成课程+板块+排课+选课+导入历史（BR11）。可选 `firstWeekMonday`（预览接口已返回，前端回传）随课程一起落库为教学周锚点。课程身份按「名称+代码+教师+学年+学期」严格匹配（**学期比较前先归一，`第一学期` 与 `1` 视为同一学期**），命中已有课程时只补选课与缺失排课，不覆盖已有数据 | ✅ |
| POST | `/api/courses/week/{week}/import` | **手动按周录入排课（已废弃，暂保留兼容）** ⚠️ 新代码请用 `POST /api/courses/{id}/schedules`。给已有课程追加一条或多条排课，支持周次区间/单双周/自定义周。`{week}` 为当前查看的教学周（1-30），**仅作冲突校验基准**（在该周重叠才拒绝，存在漏判），前端全部迁移后删除 | ⚠️ 废弃 |
| GET | `/api/courses/import/history` | 导入历史（ImportHistory，按时间倒序） | ✅ |

#### 3.2.1 个人课表接口变更（#32，待审）

沿用 §3.2 路径。服务端从登录身份取得用户，按用户和课程查本人有效选课，再按选课和排课 ID 定位课次。客户端不得指定归属。无登录返回 401，未选课或课次不属于本人统一返回 404。并发版本不符返回 409 并要求刷新。写入与版本递增在同一事务完成。

所有课表写入（含确认、旧接口、批量退课、导入）提交 `scheduleRevision` 及已有选课的 `revision`。事务内按用户和学期以预期版本为条件更新学期行，受影响行数为零则回滚并返回 409。取得写入权后复核选课版本、待删待办清单和最终课表全部有效周次。关联、解绑、改绑也须与退课串行校验，避免预览后误删。整批成功才提交版本和基线，返回新版本。

| 操作 | 目标行为 |
|---|---|
| 列表、建课、选课、确认 | 按课程号唯一匹配，缺号须补齐。返回公共 ID、正式资料、本人显示值、确认状态及两级版本。选课只建立本人关系，不从其他学生复制课次。确认只激活本人的安排 |
| `PUT /api/courses/{id}` | 只接受 `displayName`、`teacherNote`、`revision` 和 `scheduleRevision`。省略表示保留，显式 null 清除覆盖。旧客户端发送公共字段时拒绝写入并提示升级，不能静默改名 |
| `GET /api/courses/{id}/schedule`、排课新增、编辑、删除及旧按周导入 | 仅返回或改动本人排课。写入携带本人选课版本，修改时只排除本人的目标记录。校验本人同学期全部周次及同批冲突 |
| 教务与 ICS 预览、确认 | 预览绑定账号、学期、来源标识和内容摘要，展示本人差异及关联待办删除清单。整批确认后按 R14 用最新来源覆盖本人手改，恢复手删课次，自动退出完整来源已移除的课程。取消、数据不完整或预览失效不写入 |
| 单门和批量退课 | 归档本人选课、停用课次、移除导入基线、删除仍关联原选课的个人待办并取消相应后续提醒。不得级联清理公共课程和讨论区 |
| 首页、周课表、课前提醒、Genie | 统一经本人有效且已确认的选课读取课次。提醒历史及稍后提醒同样校验收件人 |

评审时需确定旧客户端升级安排、课程号缺失时的补录提示及历史数据核对责任人。未经批准不变更当前接口。

### 3.3 待办 `/api/events`（原 `/api/ddls`，Todo）

**目标变更（待审）**　个人待办新增、编辑和查询支持 `linkedEnrollmentId`。新增时省略或传 null 表示不关联。编辑时省略保留现状，传 null 解绑，传本人有效且已确认的选课 ID 绑定或改绑。服务端按登录用户校验归属，越权或无效选课返回 404，不写入。前端“关联课程”开关由该键是否为空决定，选择器展示课程号和课程名。下表标记仅表示现有接口可用。

> 路径为 `/api/events`，实体为 `Todo`。`type` / `priority` 为枚举字符串。

| 方法 | 路径 | 说明 | 状态 |
|---|---|---|---|
| GET | `/api/events?type=&from=&to=&courseId=&scope=&status=` | 待办列表（全部参数可选；`from`/`to` 为时间过滤） | ✅ |
| GET | `/api/events/{id}` | 待办详情 | ✅ |
| POST | `/api/events` | 新增待办（Course 范围自动通知选课学生） | ✅ |
| PUT | `/api/events/{id}` | 更新待办 | ✅ |
| DELETE | `/api/events/{id}` | 删除待办 | ✅ |
| POST | `/api/events/{id}/complete` | 标记完成（TodoStatus→Completed） | ✅ |
| POST | `/api/events/{id}/subscribe` | 订阅待办（收提醒） | ✅ |
| DELETE | `/api/events/{id}/subscribe` | 取消订阅 | ✅ |

**请求字段（POST/PUT）**：
```json
{
  "type": "Assignment",
  "scope": "Course",
  "title": "第三章作业",
  "description": "P12 第 3 题",
  "dueTime": "2026-11-25T23:59:00+08:00",
  "location": "线上提交",
  "priority": "High",
  "courseOfferingId": "guid"
}
```

### 3.4 首页 `/api/home`

| 方法 | 路径 | 说明 | 状态 |
|---|---|---|---|
| GET | `/api/home/timeline` | 首页时间线（今日课程 + 近期待办 + 下一节课） | ✅ |
| GET | `/api/home/agenda?days=1\|3\|7&type=&tzOffsetMinutes=480` | 首页日程：按天返回未来 N 天（1-7，前端提供 1/3/7 三档）的**课程**与**待办**，`type` 可按待办类型过滤。课程用教学周锚点换算成具体日期与节次时间；缺锚点的学期列在 `missingCalendars`，前端据此提示先导入课表 | ✅ |

**响应结构**：
```json
{
  "today": [ { "id": "...", "type": "Lecture", "title": "...", "startTime": "...", "location": "...", "courseName": "..." } ],
  "upcoming": [ { "id": "...", "type": "Assignment", "title": "...", "dueTime": "...", "priority": "High", "courseName": "..." } ],
  "nextClass": { "id": "...", "title": "...", "startTime": "...", "location": "..." }
}
```

### 3.5 提醒 `/api/reminders`

| 方法 | 路径 | 说明 | 状态 |
|---|---|---|---|
| GET | `/api/reminders/pending` | 当前用户待发送的提醒投递列表 | ✅ |
| POST | `/api/reminders/{id}/triggered` | 标记某条提醒已触发 | ✅ |
| POST | `/api/reminders/{id}/snooze` | 稍后提醒（body：`{ "snoozeMinutes": 10 }`，1～1440） | ✅ |
| GET | `/api/reminders/rules` | 用户的提醒规则列表 | ✅ |
| PUT | `/api/reminders/rules` | 批量更新提醒规则 | ✅ |
| GET | `/api/reminders/logs` | 提醒投递日志（ReminderDelivery 历史） | ✅ |
| GET | `/api/reminders/settings` | 免打扰时段等提醒设置 | ✅ |
| PUT | `/api/reminders/settings` | 更新免打扰设置（时段变化后重建提醒计划） | ✅ |

> 提醒生成由后端 Hangfire 定时任务 `reminder-sweep` 驱动（默认每 5 分钟扫描），前端无需主动调用生成接口。
>
> **提醒设置（免打扰）契约**：`GET` / `PUT` `/api/reminders/settings` 均使用对象 `{ "quietHoursEnabled": bool, "quietHoursStartHour": int, "quietHoursStartMinute": int, "quietHoursEndHour": int, "quietHoursEndMinute": int }`（默认 `22:00–06:00`）。小时取值 0～23、分钟取值 0～59，开始与结束不能相同；结束时间早于开始时间表示跨午夜窗口。落在窗口内的提醒计划会**顺延到窗口结束**（不丢弃）；规则上的 `RespectQuietHours=false` 时该条规则不参与顺延。时区由服务端按 +08:00 解释，不出现在接口中。

#### 3.5.1 提醒渠道与课前提醒（2026-12-14）

`GET/PUT /api/reminders/settings` 新增：

- `inAppRemindersEnabled`、`localNotificationsEnabled`：页面内和浏览器通知开关。旧账号默认true；Push/邮件传输服务未实现。
- `classRemindersEnabled`：默认false；`reminderAcademicYear`、`reminderSemester`选择课程学期。
- `firstWeekMonday`：ISO日期，必须为第一教学周周一；启用时必填。
- `classReminderOffsetMinutes`：0–1440，默认15；`classReminderChannel`为InApp或LocalNotification。

待发送与历史响应扩展 `kind`（Todo/Class）、`courseOfferingId`、`classStartTime`。Class类型的`eventId`为排课ID，前端应使用courseOfferingId进入课程，不应跳到待办详情。

原有triggered和snooze端点同时处理课程和待办记录，均校验当前账号。课程推迟时间必须早于上课时间。课程记录存于ClassReminderDeliveries，以ScheduleId/UserId/ClassStartTime/Channel唯一；后台扫描与待发送查询同步未来两周计划，遵守当前学期、确认状态、活跃选课、周次与免打扰。已触发记录不重复创建。

### 3.6 校园公共论坛

以下接口均需登录。全站列表只返回 BoardId 为空的公开帖。[第二期推荐](docs/public-forum-phase2.md)综合有效选课、时间、互动和关注。各模式同分按发布时间和 ID 降序稳定分页，同帖匹配多标签仍只计一次。正文和标题搜索同时匹配课程号和课程名。旧讨论的详情、互动、收藏、搜索和 AI 反馈保留原成员检查。

| 方法 | 路径 | 说明 | 状态 |
|---|---|---|---|
| GET | `/api/boards/{boardId}/posts?page=&pageSize=&zone=` | 课程看板帖子列表（分页） | ✅ |
| GET | `/api/course-tags?search=` | 已确认公共课程的 id、name、code，支持名称和课程号过滤 | ✅ |
| GET | `/api/posts` | search、zone、courseId、sort=latest、recommended、hot、featured 或 mine、page、pageSize（1–50）。返回 items、total、page、pageSize，每条含 tags、isPinned、isFeatured | ✅ |
| GET | `/api/community` | followed 为本人关注的标签 ID，hot 为近七天发帖量前六的标签 id 和 count，unread 为本人的未读数 | ✅ |
| GET | `/api/community/search` | 交流角全局搜索 v2，返回完全匹配、相似匹配和可选的 AI 总结 | ✅ |
| PUT、DELETE | `/api/community/follows/{courseId}` | 关注或取消关注，成功返回 204 | ✅ |
| GET | `/api/community/comments`、`/api/community/messages` | 我的评论、收到的互动，page 从 1 开始，每页 10 条，返回 total 和 items。消息的 id 用于标记已读，commentId 指向新回复，点赞时为空 | ✅ |
| PUT | `/api/community/messages/read` | 传查询参数 id 标记本人单条消息，省略时全部已读 | ✅ |
| PUT | `/api/community/highlights/{postId}` | 管理员提交 isPinned 与 isFeatured 两个布尔值，非管理员返回 403 | ✅ |
| POST | `/api/posts` | title（1–100）、content（1–2000）、zone（QnA 或 Casual）、可选 teachingWeek（1–30）、courseIds（0–3 个不同的有效公共课程 ID）。成功返回 201 | ✅ |
| POST | `/api/boards/{boardId}/posts` | 已停用，返回 410，防止旧客户端在未提示范围时公开发帖 | 已停用 |
| GET | `/api/posts/{id}` | 帖子详情及可见楼层 | ✅ |
| POST | `/api/posts/{id}/comments` | 发表评论，可选 parentCommentId 指向直接回复目标。跨帖、已删除、不可见或非人工目标返回 400。根评论删除后仍可回复其可见子评论 | ✅ |
| DELETE | `/api/posts/{id}` | 删帖（仅作者本人；非作者返回 404，不泄露存在性。管理员治理他人内容走 §3.6.1 的 `/api/admin/remove`） | ✅ |
| GET | `/api/boards` | 我加入的看板列表（从 Enrollment 推导） | ✅ |
| GET | `/api/posts?boardId=&search=` | 搜索帖子（关键词匹配标题/正文，仅用于旧帖，分页同列表） | ✅ |
| POST | `/api/posts/{id}/like` | 点赞 / 取消（幂等 toggle，返回 `{ liked, likeCount }`） | ✅ |
| DELETE | `/api/posts/comments/{id}` | 作者软删除评论，保留楼层 | ✅ |
| POST | `/api/reports` | 举报公开帖子或人工评论，body 为 postId、可选 commentId 与 1–300 字 reason；同一用户对同一对象只保留一条开启中的举报 | ✅ |

#### 交流角搜索 v2（#48）

登录后使用 `Authorization: Bearer <token>` 请求 `GET /api/community/search?q=DDL&zone=QnA&limit=20`。仅搜索公开 Feed（`BoardId == null`）。课程标签允许未选课用户检索，旧课程板块帖子不进入结果或摘要。原 `GET /api/posts?search=` 与板块内搜索保持兼容。

| 参数 | 规则 |
|---|---|
| `q` | 必填，去除首尾空白后 1–50 个 Unicode 码点，匹配标题、正文、课程名称或课程号。去除首尾空白后为空返回 400；只含标点（如 `???`、`！！！`）没有可检索内容，返回 200 空结果；只含符号（如全角 `＋＋`、emoji）仍按字面检索 |
| `courseTag` | 可选，不超过 100 字，课程名称或课程号，忽略大小写精确筛选。前端将标签 ID 转为课程号 |
| `zone` | 可选，`QnA` 或 `Casual` |
| `limit` | 可选，1–30，默认 20，无分页 |

缺少有效身份返回 401。关键词、分区或条数不合法返回 400。无结果返回 200，示例为 `{"query":"未命中","summary":null,"summaryPostCount":0,"items":[]}`。

以下为只有一条结果时的 200 响应示例。

```json
{
  "query": "DDL",
  "summary": null,
  "summaryPostCount": 0,
  "items": [{
    "postId": "00000000-0000-0000-0000-000000000001",
    "title": "数据库实验 DDL",
    "excerpt": "周五提交实验报告。",
    "authorNickname": "同学A",
    "boardName": "数据库",
    "courseTags": ["数据库"],
    "createdAt": "2026-12-24T10:00:00",
    "matchType": "Exact",
    "similarity": null,
    "url": "/posts/00000000-0000-0000-0000-000000000001"
  }]
}
```

- 先返回标准化后直接命中的 `Exact`，再返回同义词或模糊召回的 `Similar`。组内按发布时间、帖子 ID 降序，最后截取 `limit` 条。只有相似项提供 0–1 的 `similarity`。公开帖的 `boardName` 取首个课程标签名，无标签为 null。标题、正文或课程标签（名称、课程号）直接包含关键词都算 `Exact`，按课程名检索时该课程的讨论即使没有重复课程名也属于用户要找的范围。
- `createdAt` 与其余帖子接口一致，为服务器本地时间且不带时区偏移；前端按本地时间渲染。
- 至少两条结果时，最多发送前五条的标题和摘录给用户配置的模型。总结最多 120 字，`summaryPostCount` 为实际参与总结的条数。关闭模型、额度耗尽且未命中缓存、超时或输出无效时仍返回帖子，`summary=null`、`summaryPostCount=0`。
- 同一进程按用户、模型、标准化关键词、全部结果 ID 和有序摘要来源缓存成功摘要 10 分钟。并发请求共享生成任务，命中不扣额度。实际调用前预扣每日共享 50 次额度中的一次，超时不退回。
- 前端提交时搜索，保持后端顺序，摘要为空时隐藏卡片。性能数据见[实库基线](docs/community-search-postgres-baseline.md)。

### 3.6.1 管理员与论坛治理 `/api/admin`

> 仅 `User.Role=Admin` 可访问；权限每次查库校验（不依赖 JWT 中的 role claim，避免 24h 窗口内降权滞后）。首个管理员由开发环境启动时读取 `Admin:Emails` 白名单引导（幂等，仅 Development）。

管理员有两类处置入口，所有动作都必须填写 1–300 字原因，并写入操作日志（`AdminAction` 记录操作人、对象、原因与时间）：

1. **举报驱动**：学生通过 `POST /api/reports` 举报公开帖子或人工评论，管理员在举报列表中逐条「移除」或「驳回」。移除会删除内容并把相关举报置为 `Removed`，驳回只关闭举报、保留内容。
2. **主动治理** 管理员可直接处理公开帖和人工评论，受限课程板块中的旧讨论仍按原权限管理。


| 方法 | 路径 | 说明 | 状态 |
|---|---|---|---|
| GET | `/api/admin/overview` | 近七天社区数据、待处理举报数、最近操作 | ✅ |
| GET | `/api/admin/users?search=&page=` | 用户列表（昵称、邮箱、角色、禁言状态），分页 | ✅ |
| GET | `/api/admin/reports?closed=&page=` | 举报列表，closed 为 true 时查看已处理记录 | ✅ |
| GET | `/api/admin/content?search=&comments=&page=` | 公开内容列表，comments=true 时查看人工评论 | ✅ |
| GET | `/api/admin/actions?search=&page=` | 操作日志，含操作人、对象、动作、原因与时间 | ✅ |
| POST | `/api/admin/users/{userId}/{operation}` | operation 为 mute、unmute、promote 或 demote，body 带 reason；不能操作自己，被禁言账号不能提升 | ✅ |
| POST | `/api/admin/reports/{reportId}/{operation}` | operation 为 remove 或 dismiss，body 带 reason | ✅ |
| POST | `/api/admin/remove` | 主动治理：body 为 postId、可选 commentId 与 reason，删除公开帖或人工评论，不要求存在举报 | ✅ |

#### 3.6.1 帖子收藏（2026-12-14）

收藏与点赞分别保存。所有接口需登录，仅能操作当前账号的收藏；收藏课程帖子需已加入该课程。

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| PUT | `/api/posts/{postId}/favorite` | 收藏，重复请求不新增记录，返回 `{ favorited, favoriteCount }` |
| DELETE | `/api/posts/{postId}/favorite` | 取消收藏，重复请求不改变状态，返回 `{ favorited, favoriteCount }` |
| GET | `/api/posts/favorites?page=1&pageSize=10` | 我的收藏，返回 `{ items, total, page, pageSize }`，按收藏时间倒序 |

帖子列表、搜索、收藏列表与详情的 PostResponse 包含 `favoritedByMe`（当前账号是否已收藏）及 `favoriteCount`（所有账号的收藏总数）。

新增 `PostFavorites` 表：`UserId`、`PostId` 为联合主键，`CreatedAt` 为 UTC 收藏时间；UserId 与 PostId 均有外键级联删除。收藏列表只返回当前仍有课程访问权限的帖子。取消收藏不改变点赞状态。

数据库升级使用 `AddPostFavorites` 迁移；Development 环境启动时自动应用。

### 3.7 Genie `/api/genie`

> Genie 提供独立问答与查询反馈，评论仅由用户发表。

| 方法 | 路径 | 说明 | 状态 |
|---|---|---|---|
| POST | `/api/genie/query?tzOffsetMinutes=480` | Genie 问答（结构化检索 + 概念问答 L1 规则抽取；`tzOffsetMinutes` 为客户端时区偏移，默认 480=+08:00） | ✅ |
| POST | `/api/genie/query/{logId}/feedback` | 对查询结果反馈（点赞/点踩，写入 QueryLog） | ✅ |

**POST `/api/genie/query` 请求**：
```json
{ "question": "这周有什么作业？" }
```
**响应**：
```json
{
  "logId": "guid",
  "answerType": "Structured",
  "intent": "UpcomingDDL",
  "answer": "共 2 项待办：...",
  "eventId": null,
  "sources": [ { "label": "...", "sourceUrl": "...", "lastVerifiedAt": "...", "verified": true } ],
  "hasUnverifiedSource": false,
  "confidence": null,
  "responseTimeMs": 35
}
```
> `confidence` 仅概念问答（Concept）有值；置信度公式为 5 项加权，详见 design §2.4。阈值默认 0.7（`Genie:ConceptThreshold`）。

#### 共用模型偏好与凭据

问答和搜索摘要共享每日调用额度。偏好接口沿用 PascalCase 属性名。

| 接口 | 契约 |
| --- | --- |
| GET /api/users/me/ai-preference | 返回 AiProvider、AiBaseUrl、AiModel、HasCustomCredential 与 DailyQuota（Limit、Used、Date），不返回密钥或密文 |
| PUT /api/users/me/ai-preference | `{"AiProvider":"School"}` 或 `{"AiProvider":"Custom"}`，成功 204 |
| POST /api/users/me/ai-credential | `{"BaseUrl":"https://example.org/v1","Model":"example","ApiKey":"<密钥>"}`，验证通过 204，失败 400 和脱敏原因 |
| DELETE /api/users/me/ai-credential | 清空密文、地址和模型，切回 School，204 |


---

## 四、design 要求但未实现的接口（分工候选）

> 以下为 design v1.3 明确要求、但后端尚未实现的能力，可分配给组员。优先级参考 design §2.5 与第五章。

| 编号 | 能力 | 关联接口 | design 依据 | 优先级 |
|---|---|---|---|---|
| C3 | GenieMemory 实体（多轮上下文） | （Genie 相关接口） | §3.1 | P2 |
| C4 | ScheduleFetcher 一键抓取（URP 课表） | `POST /api/courses/import/ics` 等 | §3.4、UC4 | P1 |
| C5 | 可选的 pgvector 检索 | Genie 概念问答 | §2.4 | P2 |
| C6 | PostgreSQL 数据库切换（当前 SQLite） | 全局 | §5.3 | P0（上线前） |
| C7 | 前端（完全空白） | 全部接口 | 全文档 | P0 |
| C9 | 课程 CRUD 补全（更新/删除/确认/课表） | `/api/courses/{id}` 等 | §3.4 | P1 |
| C10 | 邮箱验证码真实验证 | `/api/auth/send-code` 等 | BR1 | P2 |
| C11 | 管理员角色校验、处置举报、删除公开内容与禁言 | `/api/admin` | 论坛治理 | P1 |

---

## 五、优先级说明

1. **P0（上线前必须）**：PostgreSQL 切换（C6）、前端（C7）。
2. **P1（核心体验）**：课表抓取导入（C4）、课程 CRUD 补全（C9）。
3. **P2（增强/打磨）**：多轮记忆（C3）、向量检索（C5）、邮箱验证码（C10）。

> 已实现接口可直接供前端对接；未实现接口按上表分工推进。后端每完成一个未实现接口，更新本清单对应状态为 ✅。
