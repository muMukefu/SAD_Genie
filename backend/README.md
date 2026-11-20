# Genie 后端基础框架

当前基础版本已将个人课程/DDL模型升级为：

- `CourseOffering + Enrollment`：共享课程与用户选课关系；
- `Todo`：统一承载作业、考试、讲座、调课和个人任务；
- `EventSubscription`：订阅仅用于校园讲座；课程事件面向全体选课学生；
- `ReminderRule + ReminderDelivery`：提醒规则与投递记录；
- `Hangfire 定时任务 reminder-sweep`：每 5 分钟后台遗漏校验（幂等）；
- `Genie 结构化检索`：安排/DDL/地点类问题走数据库 + 固定模板，附来源与最后确认时间；
- `Genie 概念问答`：RAG + 加权置信度，板块 QnA 帖子为语料，不足阈值拒答；
- `共享课程板块`：发帖/评论（QnA 帖子即 Genie 检索语料）；
- Controller / Service / Data 三层结构。

## 概念问答（通道二）

`POST /api/genie/query` 中的概念问题走 RAG 管线：

匹配课程 → 检索板块 QnA 帖子（2-gram 关键词评分 + 新鲜度衰减）→ 加权置信度
（CourseMatch / RetrievalRelevance / SourceCoverage / SourceFreshness / SourceAgreement，
权重在 `appsettings.json` 的 `Genie:ConceptWeights`，自动归一化，随评测校准）→
达阈值（`Genie:ConceptThreshold`，默认 0.7）生成带引用回答，否则明确拒答并推荐提问对象。

- 回答生成可插拔（`IAnswerGenerator`）：当前为 L1 抽取式（选取帖子中最相关句子 + 引用，
  不调用大模型）；接入 API Key 后可替换为 LLM 生成（`UsedModel` 会记录在 QueryLog）；
- 检索可插拔（`IConceptRetriever`）：SQLite 阶段用关键词评分，切换 PostgreSQL 后可换 pgvector；
- 回答明确标注"来自同学分享、属建议性回答"，界面展示引用与置信度；
- 拒答时记录实际置信度（QueryLog.Confidence），用于阈值校准；
- 板块内容属于未确认来源，响应 `hasUnverifiedSource=true` 提示。

## Genie 结构化检索（通道一）

`POST /api/genie/query`，首批意图：

| 意图 | 示例问题 | 数据来源 |
| --- | --- | --- |
| NextClass | 我下节课是什么 | CourseSchedule（节次，时间映射由前端节次表完成） |
| UpcomingDDL | 这周有什么ddl | Assignment 待办（有截止时间） |
| ExamQuery | 数据库考试什么时候 | Exam 事件 |
| LectureQuery | 最近有哪些讲座 | Campus 范围 Lecture 事件 |
| LocationQuery | 数据库在哪上课 | 事件地点 + 课表教室 |
| ScheduleChangeQuery | 明天有没有调课 | 调课类型已随 Todo 对齐 design 移除，当前返回"暂无" |
| ConceptQuery | 什么是依赖倒置 | 概念问答通道（后续步骤，当前引导到课程板块） |
| Unknown | 天气怎么样 | 拒答并给出可问范围 |

设计约束：

- 事实一律来自数据库，不允许模型补全或猜测；无数据明确说"暂无"；
- 回答附来源标签（学校系统/教师发布/用户录入/同学共享/自动导入）与最后确认时间，
  未确认信息附加提示；
- 已取消事件不返回，已过期事件标注"已结束"，地点未定标注"地点尚未确定"；
- 课程名支持部分匹配（"数据库"命中《数据库系统》），命中多门课程时分别列出；
- 支持 今天/明天/后天/本周/下周/周X/下周三 时间表达与 `tzOffsetMinutes` 时区；
- 意图分类器可插拔（`IGenieIntentClassifier`），当前为规则版，后续可替换为 LLM 分类器；
- 每次查询写入 `QueryLog`（意图、是否成功、耗时、引用、用户点赞/点踩），用于评测；
- 混合问题（"考试什么时候+该复习什么"）：结构化部分作答，复习建议明确标注为后续能力。

## 提醒闭环（已实现）

1. 创建/更新事件 → 按事件类型默认规则生成提醒计划（作业 24h/6h，考试 7d/1d/2h，讲座 1d/1h，调课立即+新上课时间点，个人任务 1h）；
2. 课程事件自动覆盖全部选课学生，后加入课程的学生自动补发计划；
3. 改期/改范围 → 先取消旧提醒再重建；删除事件级联清除；标记完成撤销全部待触发提醒；
4. 用户可整体替换某事件类型的规则（`PUT /api/reminders/rules`），支持稍后提醒（snooze）与提醒日志；
5. 客户端通过 `GET /api/reminders/pending` 拉取计划注册本地通知，触发后回传 `triggered`。

## 本地启动

```powershell
cd backend\Genie.Api
dotnet restore
dotnet tool restore
dotnet tool run dotnet-ef database update
dotnet run
```

接口调试示例见 `Genie.Api/Genie.Api.http`，Swagger 在开发环境启用。

## 测试

```powershell
cd backend
dotnet test
```

`Genie.Api.Tests` 覆盖提醒闭环验收场景：默认三条提醒、改期重建、删除清理、
完成后不再提醒、扫描幂等与遗漏补齐、讲座退订撤销、课程事件覆盖全体选课学生、
后加入补发、调课立即提醒、自定义规则重建；Genie 结构化检索：考试查询、
无数据说明、课程名部分匹配、DDL 排序、下一节课、调课、取消排除、过期标注、
讲座、未确认来源提示、概念/未知拒答、反馈埋点、混合问题、英文意图路由；
概念问答：充分语料带引用回答、无/单条/无关语料拒答、课程匹配度影响、阈值配置、
置信度因子与权重归一化、新鲜度衰减；板块：发帖/列表/评论/删除与权限校验。

## 当前边界

- 目前使用 SQLite，面向开发和小规模内测；DateTimeOffset 范围比较与排序在内存完成，切换 PostgreSQL 后可下推；
- 后端负责生成提醒计划与遗漏校验，实际手机本地通知由后续 Capacitor 前端注册；
- 概念问答的检索为关键词评分（无向量检索），回答生成为抽取式（未接大模型 API）；
- 课程资料（课件/教材）检索未接入，当前语料为板块 QnA 帖子；
- 课表 ICS/URP 导入和讲座数据适配器尚未接入；
- 注册暂不限制校园邮箱，模型已预留 `StudentId` 和 `IdentityStatus`；
- 首页"下一节课"仅给出节次，节次→时间映射由前端节次表完成，周次奇偶校验待配置学期开始周后支持。
