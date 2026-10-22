# 数据库设计与 API 接口清单

> 项目：济你太美 Genie
> 版本：v1.0（2026-10-22）
> 对应 SRS：System Analysis & Design Assignment_1-SRS Submission v1.0

---

## 一、数据库 ER 设计

### 实体关系总览

```
User (1) ──< (N) Course
User (1) ──< (N) ImportHistory
User (1) ──< (N) Post
User (1) ──< (N) Comment
User (1) ──< (N) ReminderLog

Course (1) ──< (N) DDL
Course (1) ──1 (1) CourseBoard      # 课程确认时自动生成板块
Course (1) ──< (N) ReminderLog

DDL (1) ──< (N) ReminderLog

CourseBoard (1) ──< (N) Post
Post (1) ──< (N) Comment             # Comment 同时承载人工评论和 AI 回答
```

### 1. User（用户）

| 字段 | 类型 | 说明 | 约束 |
|------|------|------|------|
| Id | Guid | 主键 | PK |
| Email | string | 校园邮箱 | Unique, 必填 |
| PasswordHash | string | 加盐哈希密码 | 必填（NFR-S1） |
| Nickname | string | 昵称 | 必填 |
| EmailConfirmed | bool | 邮箱是否验证 | 默认 false |
| AIDisabled | bool | 是否关闭 AI 兜底 | 默认 false（NFR-AI4） |
| CreatedAt | DateTime | 注册时间 | |
| UpdatedAt | DateTime | 更新时间 | |

### 2. Course（课程）

| 字段 | 类型 | 说明 | 约束 |
|------|------|------|------|
| Id | Guid | 主键 | PK |
| UserId | Guid | 所属用户 | FK → User |
| Name | string | 课程名 | 必填 |
| Teacher | string? | 教师 | 可空 |
| WeekRange | string | 周次范围 | 如 "1-16" 或 "1-8,10-16" |
| DayOfWeek | int | 星期 | 1-7 |
| StartPeriod | int | 开始节次 | 必填 |
| EndPeriod | int | 结束节次 | 必填 |
| Classroom | string? | 教室 | 可空 |
| Status | enum | 确认状态 | Pending / Confirmed（BR1） |
| IsConflicted | bool | 是否冲突标记 | 默认 false |
| Source | enum | 数据来源 | Manual / ICS（BR2） |
| CreatedAt | DateTime | | |
| UpdatedAt | DateTime | | |

**业务规则**：
- BR1：Status=Pending 的课程不触发提醒、不生成板块、不出现在首页/周视图
- BR2：手动数据（Source=Manual）始终优先于导入数据

### 3. DDL（作业截止）

| 字段 | 类型 | 说明 | 约束 |
|------|------|------|------|
| Id | Guid | 主键 | PK |
| CourseId | Guid | 所属课程 | FK → Course |
| UserId | Guid | 所属用户 | FK → User |
| Title | string | 作业标题 | 必填 |
| DueTime | DateTime | 截止时间 | 必填 |
| ReminderAdvance | string | 提醒提前量 | 默认 "24h,6h,1h" |
| IsCompleted | bool | 是否完成/归档 | 默认 false |
| Source | enum | 来源 | Manual / Canvas（迭代二） |
| CreatedAt | DateTime | | |
| UpdatedAt | DateTime | | |

### 4. CourseBoard（课程板块）

| 字段 | 类型 | 说明 | 约束 |
|------|------|------|------|
| Id | Guid | 主键 | PK |
| CourseId | Guid | 对应课程 | FK → Course, Unique（1:1） |
| Name | string | 板块名 | 默认取课程名 |
| CreatedAt | DateTime | 课程确认时自动生成 | |

### 5. Post（帖子）

| 字段 | 类型 | 说明 | 约束 |
|------|------|------|------|
| Id | Guid | 主键 | PK |
| BoardId | Guid | 所属板块 | FK → CourseBoard |
| AuthorId | Guid | 作者 | FK → User |
| Title | string | 标题 | 必填 |
| Content | string | 正文（纯文本） | ≤2000 字 |
| Zone | enum | 分区 | Q&A（学习问答）/ Casual（闲聊分享） |
| TeachingWeek | int? | 教学周 | Q&A 分区自动附加（Genie 上下文） |
| ReplyCount | int | 回复数（冗余） | 默认 0 |
| HasHumanReply | bool | 是否有人工回复 | Genie 触发条件 |
| CreatedAt | DateTime | | |
| UpdatedAt | DateTime | | |

### 6. Comment（评论 / AI 回答）

| 字段 | 类型 | 说明 | 约束 |
|------|------|------|------|
| Id | Guid | 主键 | PK |
| PostId | Guid | 所属帖子 | FK → Post |
| AuthorId | Guid? | 作者（AI 回答时为 null） | FK → User, 可空 |
| Content | string | 内容 | 必填 |
| IsAI | bool | 是否 AI 生成 | 默认 false |
| AISources | string? | 引用来源（JSON 数组） | AI 回答必填（NFR-AI1） |
| AILevel | enum? | L1 规则 / L2 大模型 | AI 回答时填写 |
| NegativeCount | int | 负反馈计数 | 默认 0（UC16） |
| IsHidden | bool | 是否被隐藏 | 2 次负反馈后置 true |
| CreatedAt | DateTime | | |

**设计说明**：Comment 表同时承载人工评论和 AI 回答，用 `IsAI` 字段区分。AI 回答的 `AuthorId` 为 null。

### 7. ReminderLog（提醒日志）

| 字段 | 类型 | 说明 | 约束 |
|------|------|------|------|
| Id | Guid | 主键 | PK |
| UserId | Guid | 所属用户 | FK → User |
| CourseId | Guid? | 关联课程 | FK → Course, 可空 |
| DDLId | Guid? | 关联 DDL | FK → DDL, 可空 |
| Type | enum | 提醒类型 | Class / DDL |
| ScheduledTime | DateTime | 计划触发时间 | |
| ActualTime | DateTime? | 实际触发时间 | |
| Status | enum | 状态 | Pending / Triggered / Failed |
| CreatedAt | DateTime | | |

**业务规则**：BR5 提醒日志用于排查"漏提醒"投诉。

### 8. ImportHistory（导入历史）

| 字段 | 类型 | 说明 | 约束 |
|------|------|------|------|
| Id | Guid | 主键 | PK |
| UserId | Guid | 所属用户 | FK → User |
| Source | string | ICS 链接或文件名 | |
| Status | enum | 结果 | Success / Failed / Partial |
| Detail | string? | 失败原因 | |
| ImportedCount | int | 导入课程数 | |
| CreatedAt | DateTime | | |

---

## 二、枚举定义

```csharp
// 课程确认状态
enum CourseStatus { Pending, Confirmed }

// 课程数据来源
enum CourseSource { Manual, ICS }

// 帖子分区
enum PostZone { QnA, Casual }

// AI 回答级别
enum AILevel { L1_Rule, L2_Model }

// 提醒类型
enum ReminderType { Class, DDL }

// 提醒状态
enum ReminderStatus { Pending, Triggered, Failed }

// 导入结果
enum ImportStatus { Success, Failed, Partial }
```

---

## 三、API 接口清单

### 通用约定

- Base URL：`/api`
- 认证：除注册/登录外，所有接口需在 Header 携带 `Authorization: Bearer {jwt}`
- 响应格式：统一为 `{ code, message, data }`
- 时间格式：ISO 8601（`2026-10-22T14:30:00Z`）

---

### 认证模块 `/api/auth`

| 方法 | 路径 | 说明 | 优先级 |
|------|------|------|--------|
| **POST** | **`/api/auth/register`** | **注册（邮箱+密码+昵称）** | **M0** |
| **POST** | **`/api/auth/login`** | **登录，返回 JWT** | **M0** |
| POST | `/api/auth/send-code` | 发送邮箱验证码 | Should |
| POST | `/api/auth/verify-email` | 验证邮箱 | Should |
| POST | `/api/auth/logout` | 登出（失效 token） | Should |

#### POST /api/auth/register

```json
// Request
{
  "email": "student@tongji.edu.cn",
  "password": "string",
  "nickname": "string"
}
// Response 201
{
  "code": 0,
  "message": "ok",
  "data": {
    "userId": "guid",
    "token": "jwt_string"
  }
}
```

#### POST /api/auth/login

```json
// Request
{
  "email": "student@tongji.edu.cn",
  "password": "string"
}
// Response 200
{
  "code": 0,
  "message": "ok",
  "data": {
    "userId": "guid",
    "token": "jwt_string",
    "nickname": "string"
  }
}
```

---

### 课表模块 `/api/courses`

| 方法 | 路径 | 说明 | 优先级 |
|------|------|------|--------|
| **GET** | **`/api/courses`** | **获取当前用户课程列表（含待确认）** | **M0** |
| **POST** | **`/api/courses`** | **新增课程（状态=Pending）** | **M0** |
| **PUT** | **`/api/courses/{id}`** | **编辑课程** | **M0** |
| **DELETE** | **`/api/courses/{id}`** | **删除课程（BR3：二次确认）** | **M0** |
| **POST** | **`/api/courses/{id}/confirm`** | **确认课程（Pending→Confirmed，触发板块生成）** | **M0** |
| GET | `/api/courses/{id}` | 课程详情 | Should |
| GET | `/api/courses/week/{week}` | 按教学周获取课表 | M1 |
| POST | `/api/courses/import/ics` | 导入 ICS 课表（UC4） | M1 |
| GET | `/api/courses/import/history` | 导入历史 | M1 |

#### POST /api/courses

```json
// Request
{
  "name": "系统分析与设计",
  "teacher": "张老师",
  "weekRange": "1-16",
  "dayOfWeek": 3,
  "startPeriod": 5,
  "endPeriod": 6,
  "classroom": "A101"
}
// Response 201
{
  "code": 0,
  "message": "ok",
  "data": {
    "id": "guid",
    "status": "Pending"
  }
}
```

#### POST /api/courses/{id}/confirm

```json
// Response 200
{
  "code": 0,
  "message": "ok",
  "data": {
    "id": "guid",
    "status": "Confirmed",
    "boardId": "guid"  // 自动生成的课程板块
  }
}
```

#### POST /api/courses/import/ics

```json
// Request
{
  "icsUrl": "https://...",      // 二选一
  "icsFile": "base64_string"     // 二选一
}
// Response 200
{
  "code": 0,
  "message": "ok",
  "data": {
    "drafts": [
      {
        "name": "课程名",
        "teacher": "教师",
        "weekRange": "1-16",
        "dayOfWeek": 1,
        "startPeriod": 1,
        "endPeriod": 2,
        "classroom": "教室"
      }
    ]
  }
}
```

---

### DDL 模块 `/api/ddls`

| 方法 | 路径 | 说明 | 优先级 |
|------|------|------|--------|
| **GET** | **`/api/ddls`** | **获取 DDL 列表（支持按课程/时间过滤）** | **M1** |
| **POST** | **`/api/ddls`** | **新增 DDL** | **M1** |
| PUT | `/api/ddls/{id}` | 编辑 DDL | M1 |
| DELETE | `/api/ddls/{id}` | 删除 DDL | M1 |
| PATCH | `/api/ddls/{id}/complete` | 标记完成/归档 | M1 |

#### GET /api/ddls

查询参数：
- `courseId`（可选）：按课程过滤
- `days`（可选）：未来 N 天内的 DDL，默认 7

```json
// Response 200
{
  "code": 0,
  "message": "ok",
  "data": [
    {
      "id": "guid",
      "courseId": "guid",
      "courseName": "系统分析与设计",
      "title": "SRS 提交",
      "dueTime": "2026-10-23T23:59:00Z",
      "isCompleted": false,
      "isOverdue": false
    }
  ]
}
```

---

### 首页模块 `/api/home`

| 方法 | 路径 | 说明 | 优先级 |
|------|------|------|--------|
| **GET** | **`/api/home/next-class`** | **下一节课（UC7）** | **M1** |
| **GET** | **`/api/home/upcoming-ddls`** | **未来 7 天 DDL** | **M1** |

#### GET /api/home/next-class

```json
// Response 200
{
  "code": 0,
  "message": "ok",
  "data": {
    "courseName": "系统分析与设计",
    "classroom": "A101",
    "startTime": "2026-10-23T10:00:00Z",
    "countdownMinutes": 120
  }
}
```

---

### 提醒模块 `/api/reminders`

| 方法 | 路径 | 说明 | 优先级 |
|------|------|------|--------|
| GET | `/api/reminders/logs` | 提醒日志（BR5 排查漏报） | M2 |
| POST | `/api/reminders/scan` | 手动触发一次提醒扫描（调试用） | M2 |
| GET | `/api/reminders/settings` | 获取提醒设置（课前提前量等） | M2 |
| PUT | `/api/reminders/settings` | 更新提醒设置 | M2 |

---

### 论坛模块 `/api/boards` & `/api/posts`

| 方法 | 路径 | 说明 | 优先级 |
|------|------|------|--------|
| **GET** | **`/api/boards`** | **获取当前用户课程板块列表** | **M2** |
| **GET** | **`/api/boards/{boardId}/posts`** | **板块帖子列表（按分区分）** | **M2** |
| **POST** | **`/api/posts`** | **发帖（UC10，含敏感词校验）** | **M2** |
| **GET** | **`/api/posts/{id}`** | **帖子详情+评论** | **M2** |
| **POST** | **`/api/posts/{id}/comments`** | **评论帖子（UC11）** | **M2** |
| DELETE | `/api/posts/{id}` | 删除帖子（本人） | M2 |
| DELETE | `/api/posts/comments/{id}` | 删除评论 | M2 |
| GET | `/api/posts/search` | 关键词搜索 | Could |
| POST | `/api/posts/{id}/like` | 点赞 | Could |

#### POST /api/posts

```json
// Request
{
  "boardId": "guid",
  "zone": "QnA",
  "title": "关于 ER 图的疑问",
  "content": "请问外键一定要建索引吗？"
}
// Response 201
{
  "code": 0,
  "message": "ok",
  "data": {
    "id": "guid",
    "zone": "QnA",
    "teachingWeek": 8
  }
}
```

#### GET /api/posts/{id}

```json
// Response 200
{
  "code": 0,
  "message": "ok",
  "data": {
    "id": "guid",
    "boardId": "guid",
    "author": { "id": "guid", "nickname": "同学A" },
    "title": "关于 ER 图的疑问",
    "content": "请问外键一定要建索引吗？",
    "zone": "QnA",
    "teachingWeek": 8,
    "createdAt": "2026-10-22T10:00:00Z",
    "comments": [
      {
        "id": "guid",
        "author": { "id": "guid", "nickname": "同学B" },
        "content": "不一定，但建议建...",
        "isAI": false,
        "createdAt": "2026-10-22T10:05:00Z"
      },
      {
        "id": "guid",
        "author": null,
        "content": "根据数据库设计理论...",
        "isAI": true,
        "aiSources": ["来源1", "来源2"],
        "aiLevel": "L2_Model",
        "negativeCount": 0,
        "isHidden": false,
        "createdAt": "2026-10-22T10:35:00Z"
      }
    ]
  }
}
```

---

### Genie AI 模块 `/api/genie`

| 方法 | 路径 | 说明 | 优先级 |
|------|------|------|--------|
| POST | `/api/genie/trigger/{postId}` | 手动触发 AI 回答（调试） | M3 |
| POST | `/api/genie/comments/{id}/feedback` | 对 AI 回答点赞/点踩（UC16） | M3 |
| GET | `/api/genie/stats` | AI 回答统计（成本/准确率监控） | M3 |

#### POST /api/genie/comments/{id}/feedback

```json
// Request
{
  "type": "up" | "down"
}
// Response 200
{
  "code": 0,
  "message": "ok",
  "data": {
    "commentId": "guid",
    "negativeCount": 2,
    "isHidden": true   // 负反馈达 2 次后自动隐藏
  }
}
```

---

## 四、优先级说明

| 标记 | 含义 | 对应迭代 |
|------|------|----------|
| **M0** | 迭代 0 必须实现 | W7-W8 |
| **M1** | 迭代 1 必须实现 | W9-W10 |
| **M2** | 迭代 2 必须实现 | W11-W12 |
| **M3** | 迭代 3 必须实现 | W13-W14 |
| Should | MVP 内尽力 | 视进度 |
| Could | 时间允许才做 | 视进度 |
