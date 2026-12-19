# Genie 后端基础框架

## 个人课表版本的升级与接口

新库可直接运行 EF 迁移。开发环境启动会自动执行迁移。**已有数据的库请先在备份副本上演练**。迁移 `20261215104841_PersonalSchedules` 会拒绝空课程号、去首尾空格后重复的课程号、缺少可信归属的排课，以及收件人与归属冲突的旧投递。出现 `ResolveCourseCodesAndScheduleOwnersFirst` 时旧库不会自动合并或分配给任意成员。

在迁移前的副本中准备 `VerifiedScheduleOwners(ScheduleId TEXT PRIMARY KEY, EnrollmentId TEXT NOT NULL)`，每个旧排课 ID 必须对应经核实的同课选课 ID。不要用课程 ID 代替选课 ID。不能确认、涉及多位收件人的记录需先按[迁移与回滚方案](../数据库设计与API接口.md#isolation-model)封存和对账。新模型不能无损降级到共享课表，恢复按备份和变更记录执行。

- `GET /api/courses/lookup?code=...` 查正式资料。课程列表返回本人选课 ID、版本、待办标题。新增或选课带查询参数 `scheduleRevision`，可由 `GET /api/courses/terms/version?academicYear=...&semester=...` 获取。已有选课写入还需 `revision`。批量退课的两个参数名都追加 `.<课程 GUID>`。收到 409 后重新查询，不能直接重放。
- 教务或 ICS 预览后把 `token`、全部 `courses` 和 ICS 的稳定日历名 `sourceKey` 发到 `POST /api/courses/import/plan`。预览有效 15 分钟。核对覆盖、退课和关联删除范围后，将清单返回的新 `token` 在 5 分钟内发到 `POST /api/courses/import/ics/confirm`。令牌保存在当前服务实例内，重启后需要重新预览。仅支持按课次展开的完整学期 ICS，缺校历标记时需补充第一周周一。
- 个人待办的 `linkedEnrollmentId` 对应本人已确认选课，传 null 解绑。退课采用逻辑删除，提醒日志仍可追溯。公共课程通知继续使用 `courseOfferingId`。


> **启动与接口对接**：见项目根目录 [`数据库设计与API接口.md`](../数据库设计与API接口.md)（含快速启动命令、Swagger 地址、全部接口清单与实现状态）。本文件只说明后端的设计背景与能力边界。

当前基础版本已将个人课程/DDL模型升级为：

- `CourseOffering + Enrollment`：共享课程与用户选课关系；
- `CourseSchedule` 目前归属共享课程。同课成员的编辑会影响彼此。[个人课表隔离评审稿](../docs/Assignment2_Design.md#r14) 提议把排课归到个人选课，待文档批准后再实施。
- `Todo`：统一承载作业、考试、答辩、讲座与自定义待办（design §3.1）；
- `EventSubscription`：订阅仅用于校园讲座；课程事件面向全体选课学生；
- `ReminderRule + ReminderDelivery`：提醒规则与投递记录；
- `Hangfire 定时任务 reminder-sweep`：每 5 分钟后台遗漏校验（幂等）；
- `Genie 结构化检索`：安排/DDL/地点类问题走数据库 + 固定模板，附来源与最后确认时间；
- `Genie 概念问答`：RAG + 加权置信度，板块 QnA 帖子为语料，不足阈值拒答；
- [校园公共论坛一期](../docs/public-forum-phase1.md) 支持全站公开问答、闲聊、课程标签和推荐。原板块仅用于受限旧讨论。
- Controller / Service / Data 三层结构。

## 概念问答（通道二）

`POST /api/genie/query` 中的概念问题走 RAG 管线：

匹配标签 → 检索可见 QnA 帖子（2-gram 关键词评分 + 新鲜度衰减）→ 加权置信度
（CourseMatch / RetrievalRelevance / SourceCoverage / SourceFreshness / SourceAgreement，
权重在 `appsettings.json` 的 `Genie:ConceptWeights`，自动归一化，随评测校准）→
达阈值（`Genie:ConceptThreshold`，默认 0.7）生成带引用回答，否则明确拒答并推荐提问对象。

- 回答生成可插拔（`IAnswerGenerator`）：当前为 L1 抽取式（选取帖子中最相关句子 + 引用，
  不调用大模型）；接入 API Key 后可替换为 LLM 生成（`UsedModel` 会记录在 QueryLog）；
- 检索可插拔（`IConceptRetriever`）：SQLite 阶段用关键词评分，切换 PostgreSQL 后可换 pgvector；
- 回答明确标注"来自同学分享、属建议性回答"，界面展示引用与置信度；
- 拒答时记录实际置信度（QueryLog.Confidence），用于阈值校准；
- 板块内容属于未确认来源，响应 `hasUnverifiedSource=true` 提示。

## 开发环境本机配置

首次拉取此变更前，请将已有的 appsettings.Development.json 备份到仓库外。仓库中的同名文件只保存共享默认值，切勿填写真实密钥。将备份放在 backend/Genie.Api/appsettings.Development.local.json，或复制共享文件为该文件并填写自己的配置。Development 环境会加载本机覆盖值，环境变量优先。本机文件不随项目发布。

## Genie 直接问答使用 DeepSeek Flash

项目临时使用限制仅适用于此后端的 DeepSeek 直接问答。北京时间 2027-01-21 00:00 起停止新调用。应用迁移 `DeepSeekProjectBudget` 后，同一数据库内的所有用户共享累计 10 元预估预算。请求前按输入 UTF-8 字节数加消息余量、最大输出预留，收到 usage 后按输入 2 元、输出 8 元每百万 tokens 保守结算。无用量返回则保留预留额。费率参考 [DeepSeek 官方价格](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/)。预算不足或到期时走本地路径。

独立数据库各自计费，重建数据库会重置估算。此限制不改变官方账户余额，不涵盖其他程序、论坛自备凭据或直接使用密钥的请求。密钥仍需在官方控制台撤销，不能随代码公开。

`POST /api/genie/query` 读取后端环境变量 `DEEPSEEK_API_KEY`。配置后重启后端即可使用 `https://api.deepseek.com/chat/completions` 的 `deepseek-flash`。只在后端设置密钥，不要写入前端、仓库或请求正文。设置 `Genie__DeepSeek__Enabled=false` 可单独停用。论坛自动回复、学校模型和向量服务仍使用各自的配置。

- 课表、作业、考试和教室优先用本地规则处理。常规查询不外呼、不扣额。支持“明儿”“早八”和指定节次，课表使用同济节次表展示起止时间。未知意图或部分无法解析的限定条件交给模型提取 intent、event 和 scopes（逐组 course、date）。服务端核对问题原文、已选课程、日期和多条件配对，再查询数据库。模型不能直接生成日程事实。
- 规则已识别的概念问题跳过分类。先检索用户有权查看的论坛讨论，在置信度达到配置阈值且至少 0.7、有两条不同来源时，将问题和相关帖子标题、正文发给 DeepSeek。只显示经过编号校验的引用。资料不足保留本地引导。
- 缺少密钥、超时、配额用尽或结果无效时沿用本地规则和抽取式回答。单次结构化解析最多 320 输出 tokens，概念回答最多 800，单次超时 8 秒。与论坛共享每用户每天 50 次额度，直接问答每次外部请求扣一次。需先分类再回答的概念问题会扣两次。
- 默认测试使用模拟接口。显式设置 `GENIE_TEST_DEEPSEEK=1` 后运行 `dotnet test backend/Genie.slnx --filter FullyQualifiedName~DeepSeek_LiveSyntheticQueries` 可复测 11 个本地日常问题、3 个概念问题和额外 1 个复杂解析样例。预期 3 次计费请求。

## AI 自动回复（#39，2026-12-19）

- 用户默认开启，等待 30 分钟。通过 `/api/users/me/ai-preference` 调整开关、0–120 整数分钟和 School/Custom。单帖可独立覆盖开关与时间，传 null 恢复继承。0 立即排队。考试周或 24 小时内的相关待办最多等 15 分钟，高优先级待办最多等 10 分钟。
- Hangfire 按发帖时间计算到期任务。改设置会取消旧任务，重算后已经到期则立即排队。每 5 分钟扫描补偿，默认内存队列适合单实例。启动时从数据库恢复已排的任务。补偿扫描每批最多 10 帖，历史积压可能跨多轮。切换共享持久化队列时需移除内存队列恢复步骤，多实例需共享 Data Protection 密钥环。
- 在 `POST /api/users/me/ai-credential` 提交 OpenAI 兼容 HTTPS 根地址（含版本路径，如 `https://example.org/v1`）、模型、密钥。服务端拼接 `/chat/completions`，Bearer 鉴权，禁用重定向和代理，验证请求最多生成 4 tokens。只有验证成功才覆盖旧凭据。再将偏好设为 Custom。删除凭据会切回 School。
- 自备模型会收到问题和授权检索到的证据文本。部署时限制出口流量并保护 `DataProtection:KeysPath`（默认 `.keys`），不要提交密钥环、请求正文或密钥。丢失密钥环后用户需要重新保存凭据。
- 每次外部生成最多输出 800 tokens，单个供应商最多 8 秒。每用户每天 50 次，按服务端本地日期重置。同一次回答尝试多个供应商只计一次，连通性验证、纯本地抽取和证据不足不计。自备不可用会尝试已启用的学校模型，最终回退 L1。手动超额返回 409，自动超额改用 L1。详情的 `aiReplySkipReason` 仅作者可见。
- 开发环境启动时自动执行 EF Core 迁移 `AiReplyPreferences`，其他环境部署前需先应用迁移，旧用户开关反转保留。运行 `dotnet test backend/Genie.slnx` 可验证 HTTP 边界、迁移、调度和模拟模型回退。

## 异步 Genie 接入外部模型和 pgvector

手动触发和定时扫描共用这些服务端配置。未启用时，后台使用关键词检索及 L1 抽取式生成。同步问答仍使用现有本地实现。

| 环境变量 | 说明 |
| --- | --- |
| Genie__Model__EnableChat | 为 true 时开启外部生成 |
| Genie__Model__Provider | 百炼设为 DashScope，省略时使用 AzureOpenAI |
| Genie__Model__BaseUrl | HTTPS API 根地址，例如 https://YOUR-RESOURCE.openai.azure.com/openai/v1/ |
| Genie__Model__AuthMode | Azure 默认使用 ApiKey，兼容服务可设 Bearer |
| Genie__Model__ApiKey | 由服务端秘密管理注入 |
| Genie__Model__ChatDeployment | 聊天部署名 |
| Genie__Model__EmbeddingDeployment | 向量部署名，启用向量检索时必填 |
| Genie__Vector__Enabled | 为 true 时开启向量检索 |
| ConnectionStrings__GenieVector | 独立 pgvector 数据库的连接串 |
| Genie__Vector__MinimumSimilarity | 余弦相似度下限，默认 0.55，可用课程评测题校准 |

1. 对已安装 pgvector 的数据库执行 backend/pgvector/init.sql。业务库继续使用现有 SQLite 迁移。为运行账号授予向量缓存表的 SELECT、INSERT、UPDATE 权限。
2. 在后端进程环境设置上表中的变量。可独立开启生成或向量检索。开启任何一项前，应确认允许向所选供应商发送问答正文。模型请求只包含问题、课程上下文与有权访问的证据文本。程序不会附带用户标识、昵称或学号。
3. 使用测试课程发帖和手动触发。到帖子详情检查 AI 评论有至少两条有效引用，再到 GET /api/genie/stats 检查外部生成调用次数。统计里的模型耗时与估算费用针对聊天生成，embedding 费用单独在供应商侧查看。
4. 给测试进程设置 GENIE_TEST_PGVECTOR_CONNECTION 后运行 dotnet test，验证真实数据库的余弦排序与权限过滤。该测试使用确定性 embedding，不消耗模型额度。

向量缓存首次从授权课程最新 500 篇问答帖中取候选，每次最多补齐 32 篇帖子向量，后续请求继续补齐。正文变动后旧向量不参与排名，删除的帖子也不会被引用。向量服务出错时回退至本地关键词检索。外部生成失败时继续尝试下一来源，证据或置信度不足时写入求助引导。

### 真实供应商验收

千问方案使用 `Genie:Model:Provider=DashScope`、`AuthMode=Bearer`、`ChatDeployment=qwen3.8-flash` 和 `EmbeddingDeployment=text-embedding-v4`。千问 AI 平台按量计费的 `BaseUrl` 为 `https://maas.qianwenaiapi.com/compatible-mode/v1`。如果使用阿里云百炼工作空间，填其 OpenAI 兼容根地址（北京地域示例 `https://{WorkspaceId}.cn-beijing.maas.aliyuncs.com/compatible-mode/v1`）。`ApiKey` 使用对应平台和地域的密钥。生成采用非思考 JSON 模式，向量请求每批最多 10 条。 [千问聊天配置](https://platform.qianwenai.com/docs/developer-guides/clients-and-developer-tools/chatbox) · [千问向量接口](https://platform.qianwenai.com/docs/api-reference/text-embedding/openai-embedding)

配置可通过上表的环境变量提供，也可写入已被 Git 忽略的 `backend/Genie.Api/appsettings.Development.local.json`。`ConnectionStrings:GenieVector` 填已执行初始化 SQL 的 PostgreSQL 数据库连接串。从仓库根目录运行以下命令。

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\backend\scripts\Test-GenieLive.ps1 -CheckConfiguration
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\backend\scripts\Test-GenieLive.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\backend\scripts\Test-GenieLive.ps1 -CheckScheduled
```

第一条命令只检查配置。第二条命令用临时 SQLite 库和合成帖子验证真实向量检索、外部回答、至少两条可打开的引用、统计计数，以及重复反馈去重、标记待复核与达到门槛后隐藏。第三条命令还会等待实际的五分钟 Hangfire 扫描，验证超时且证据不足的帖子自动收到引导、最近发布的帖子不被处理、外部模型调用数不变。这一项需要 `PATH` 中有 `sqlite3`，用于回拨临时库里测试帖的创建时间。实际验收会使用所配置供应商的额度，并向指定向量库写入合成数据的缓存。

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

1. 创建/更新待办 → 按类型默认规则生成提醒计划（作业 24h/6h，考试 7d/1d/2h，答辩 3d/1d/2h，讲座 1d/1h，自定义 1d）；
2. 课程事件自动覆盖全部选课学生，后加入课程的学生自动补发计划；
3. 改期/改范围 → 先取消旧提醒再重建；删除事件级联清除；标记完成撤销全部待触发提醒；
4. 用户可整体替换某事件类型的规则（`PUT /api/reminders/rules`），支持稍后提醒（snooze）与提醒日志；
5. 客户端通过 `GET /api/reminders/pending` 拉取计划注册本地通知，触发后回传 `triggered`。

## 测试覆盖

`Genie.Api.Tests` 覆盖提醒闭环验收场景：默认三条提醒、改期重建、删除清理、
完成后不再提醒、扫描幂等与遗漏补齐、讲座退订撤销、课程事件覆盖全体选课学生、
后加入补发、自定义规则重建；Genie 结构化检索：考试查询、
无数据说明、课程名部分匹配、DDL 排序、下一节课、取消排除、过期标注、
讲座、未确认来源提示、概念/未知拒答、反馈埋点、混合问题、英文意图路由；
概念问答：充分语料带引用回答、无/单条/无关语料拒答、课程匹配度影响、阈值配置、
置信度因子与权重归一化、新鲜度衰减；板块：发帖/列表/评论/删除与权限校验。

> 测试运行命令见 [`数据库设计与API接口.md`](../数据库设计与API接口.md) 的「快速启动」章节。

## 当前边界

- 目前使用 SQLite，面向开发和小规模内测；DateTimeOffset 范围比较与排序在内存完成，切换 PostgreSQL 后可下推；
- 后端负责生成提醒计划与遗漏校验，实际手机本地通知由后续 Capacitor 前端注册；
- 同步概念问答使用关键词评分与 L1 抽取。异步 Agent 可通过配置启用外部聊天生成和 pgvector 检索；
- 课程资料（课件/教材）检索未接入，当前语料为板块 QnA 帖子；
- 课表 ICS/URP 导入和讲座数据适配器尚未接入；
- 注册暂不限制校园邮箱，模型已预留 `StudentId` 和 `IdentityStatus`；
- 首页"下一节课"仅给出节次，节次→时间映射由前端节次表完成，周次奇偶校验待配置学期开始周后支持。
