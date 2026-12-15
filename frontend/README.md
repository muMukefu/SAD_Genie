# 济你太美 Genie 前端

React + TypeScript（strict）+ Vite + React Router 的 PWA，按 `backend/Genie.Api` 现有接口落地。服务端数据由 TanStack Query 管理，登录会话用 Context 维护，样式采用 CSS Modules 与全局设计变量。

## 已验证环境

| 工具 | 版本 |
| --- | --- |
| Node.js | 24.11.1 |
| npm | 11.6.2 |
| 后端 | ASP.NET Core（`net8.0`），本地仅安装 .NET 10 运行时，需 `DOTNET_ROLL_FORWARD=Major` |
| 构建产物 | `frontend/dist/` |

## 启动前置

1. 启动后端并应用本地迁移（首次）：

   ```powershell
   cd backend\Genie.Api
   dotnet tool restore
   $env:DOTNET_ROLL_FORWARD='Major'
   # 可选：使用独立联调库，避免污染日常数据
   $env:ConnectionStrings__DefaultConnection='Data Source=genie-frontend-dev.db'
   dotnet tool run dotnet-ef database update
   dotnet run --urls "http://localhost:5220"
   ```

   浏览器打开 `http://localhost:5220/health` 应返回 `Healthy`；Swagger 位于 `http://localhost:5220/swagger`。

2. 前端环境变量：复制 `.env.example` 为 `.env.local`（可选，默认值即可用）。

   | 变量 | 默认 | 说明 |
   | --- | --- | --- |
   | `VITE_API_BASE_URL` | `/api` | 浏览器请求的同源前缀，客户端可见，勿放密钥 |
   | `API_PROXY_TARGET` | `http://localhost:5220` | Vite 开发代理目标，仅配置进程读取 |

3. 安装与启动：

   ```powershell
   cd frontend
   npm ci
   npm run dev
   ```

   访问 `http://localhost:5173`。浏览器请求同源 `/api`，由 Vite 代理到后端并保留 `/api` 前缀。

### 本地启用管理员复核

验收 [#26](https://github.com/muMukefu/SAD_Genie/issues/26) 时，使用包含 [后端 PR #25](https://github.com/muMukefu/SAD_Genie/pull/25) 的 API 服务。联调版本为 `7c1ab89`。仅启动旧版后端时，登录响应缺少 `role`，前端会隐藏复核入口。

1. 按上面的启动步骤使用独立联调库，注册一个专用测试账号，另保留一个普通学生账号。
2. 停止后端，在同一个 PowerShell 窗口、同一个数据库配置下执行以下命令。将示例邮箱替换为刚注册的测试邮箱。

   ```powershell
   $env:ASPNETCORE_ENVIRONMENT = 'Development'
   $env:Admin__Emails__0 = 'reviewer@example.test'
   dotnet run --no-launch-profile --urls "http://localhost:5220"
   ```

3. 退出并重新登录测试账号，打开「我的」→「AI 回答复核」。原会话不会自动获取新角色。

后端仅在 Development 启动时按邮箱提升已有账号，原密码不变。若需自动创建新账号，还需在后端本地配置 `Admin:DefaultPassword`。不要把密码写入前端环境变量或提交到仓库。移除邮箱配置不会撤销库中已授予的角色。

## 可用脚本

| 命令 | 作用 |
| --- | --- |
| `npm run dev` | 开发服务器（默认 5173） |
| `npm run build` | `tsc --noEmit` + 生产构建，输出 `dist/` |
| `npm run preview` | 预览生产构建（默认 4173） |
| `npm run lint` | ESLint（TypeScript、React Hooks 规则） |
| `npm run typecheck` | TypeScript strict 检查 |
| `npm run test` | Vitest 单次运行后退出 |

## 路由

| 路由 | 页面 |
| --- | --- |
| `/login`、`/register` | 登录、普通邮箱注册；成功后回首页或经校验的站内目标 |
| `/home` | 按今天、未来 3 天或未来 7 天展示课程和待办，支持待办类型筛选及建课、建待办快捷入口 |
| `/courses`、`/courses/new` | 我的课程（搜索、批量退课）、手动创建（至少一条排课，初始为 Pending） |
| `/courses/:courseId` | 课程详情：确认、编辑、退课、排课与课程待办 |
| `/courses/timetable` | 周课表：学期切换、选周、单双周/自定义周过滤、冲突并排 |
| `/courses/import`、`/courses/import/history` | 教务/ICS 导入预览与确认、导入历史 |
| `/todos`、`/todos/new`、`/todos/:id`、`/todos/:id/edit` | 待办列表（类型/状态筛选）、新建、详情、个人待办编辑 |
| `/boards`、`/boards/:boardId`、`/boards/:boardId/new`、`/posts/:postId` | 课程板块入口、分区与分页、发帖、帖子详情与评论 |
| `/genie` | Genie 同步查询、来源、置信度、赞/踩反馈 |
| `/me`、`/me/reminders` | 登录信息与退出、待发送提醒、规则、历史、设置 |
| `/me/favorites` | 当前账号收藏的课程帖子 |
| `/admin/reviews` | AI 回答复核队列，仅管理员可从「我的」进入。学生直接访问会返回 `/me` |

根路径跳转 `/home`；未知路由显示应用内 404。未登录访问业务页面会跳回登录并保留站内目标。

## 实现说明

- **请求层**：统一 `fetch` 封装，自动附加 `Authorization: Bearer`；归一化 ProblemDetails、`{message}`、字段 `errors` 与空响应体；204 视为空响应。空体 401 会清理会话与查询缓存，带 `detail` 的业务 401（如论坛未选课）只提示不登出。FormData 由浏览器生成 multipart，不手动设置 Content-Type。
- **课程管理**：手动建课为 Pending，不生成板块；确认后按接口返回的 `status`/`boardId` 刷新，只有 `Confirmed` 且 `boardId` 非全零 UUID 才显示板块与发帖入口。编辑只提交改动字段，教师/代码传空字符串=清空；退课二次确认，404 提示后刷新课程列表。
- **周课表**：按课程列表生成学年学期选项，逐课程拉取排课并独立缓存/重试；先按 `[startWeek, endWeek]` 闭区间过滤，再应用 Every/Odd/Even/Custom；冲突课程用贪心泳道并排显示，移动端横向滚动。节次时间使用与后端 `TongjiPeriodTable` 一致的同济作息表（第 2 节 08:50–09:35）。
- **课表导入**：教务凭据只存在页面内存，成功预览后清空密码；获取学期列表后用名称作为 `termName`。ICS 支持文件或文本、可选学年/学期/第一周周一（校验周一）。预览支持勾选、逐课程与逐排课编辑、顶层学年学期回填全部草稿；确认只提交勾选课程，提交中禁用按钮且不自动重试，网络结果不明确时提示先核对课程与历史。请求切换会中止上一轮预览。
- **会话**：JWT 存于当前标签页 `sessionStorage`，按 `exp` 校验过期；退出清除会话与全部查询缓存。
- **首页日程**使用 `GET /api/home/agenda`，传入 `days=1/3/7`、`tzOffsetMinutes=480` 和可选的待办 `type`。范围含今天，课程和待办按日期分别展示。缺少校历的学期列在 `missingCalendars`，页面提示导入课表，不推算上课日期。
- **排课**随 `POST /api/courses` 一并提交。草稿逐条比较共同生效的周次、星期和节次，后端校验与已有课表的冲突。课程详情通过 `POST /api/courses/{id}/schedules` 追加，通过 `PUT` 或 `DELETE /api/courses/{id}/schedules/{scheduleId}` 修改或删除单条排课。删除排课保留课程。
- **批量退课**通过「我的课程 → 批量管理」进入。全选仅作用于当前搜索结果，修改搜索条件后清空选择。确认后调用 `POST /api/courses/batch-unenroll`，按实际退课数量反馈结果。最后一名成员退课可能导致课程与板块内容一并清理。
- **时间**：表单把本地输入按 `+08:00` 序列化；首页与 Genie 显式传 `tzOffsetMinutes=480`。
- **待办权限**：首版仅「个人」待办提供完成、编辑、删除；校园讲座提供订阅/退订；课程与校园共享事项只读（DTO 未返回创建者标识）。
- **提醒**：页面可见时每分钟同步 `pending`；到点 15 分钟内的投递以站内横幅显示并回传 `triggered`，失败可重试，404 刷新清单；按用户 + 投递 ID 在 `localStorage` 去重（尽力避免多标签页重复）；规则按类型整组替换。
- **PWA**：`public/manifest.webmanifest`、192/512 图标与 `public/sw.js`。离线仅展示应用壳与断网状态，`/api` 一律走网络。Service Worker 仅在生产构建注册。

### AI 回答复核

登录响应中的 `role` 随会话保存在当前标签页。只有 `Admin` 能看到入口，后端对每次复核请求独立鉴权。页面按服务器返回的顺序展示课程、帖子标题、AI 回答、负反馈次数、回答时间和可用的首次反馈时间。当前接口未提供用户身份信息。

| 操作 | 请求 | 页面行为 |
| --- | --- | --- |
| 查看队列 | `GET /api/admin/review-queue?page=1&pageSize=10` | 从第 1 页开始，每页 10 条。支持刷新、空列表提示与加载失败重试 |
| 通过 | `POST /api/admin/reviews/{commentId}/pass` | 恢复回答可见性 |
| 驳回 | `POST /api/admin/reviews/{commentId}/reject` | 确认后隐藏回答，取消不提交 |

操作使用回答的 `commentId`。提交期间禁用操作按钮。收到 204 后刷新队列，末页清空时回到有效页。若其他管理员已处理该回答，接口返回 404，页面会提示并重新拉取队列。

## 生产部署

- 执行 `npm run build`，将 `dist/` 交给静态服务器或反向代理托管。
- 将同源 `/api` 转发到后端并保留前缀；其余已实现前端深链回退到 `index.html`，同时透传 API 自身状态码。
- PWA 安装需 HTTPS 或 `localhost`；首次加载后应用壳可离线打开，API 请求不缓存。

## 提醒基础功能（2026-12-14）

进入「我的 → 提醒设置 → 设置」：

1. 可分别开启页面内提醒、浏览器通知；浏览器通知需点击「允许浏览器通知」授权。未授权的记录不会误标为已发送。
2. 启用课前提醒后，选择已确认课程的学期，自动读取导入课表保存的第一教学周周一（无需手填），设置提前量（0–1440分钟）和提醒渠道。
3. 保存后进入「待发送」，可见带「课前提醒」标识的课程、节次、教室、提醒时间及上课时间。点击课程进入课程详情；支持推迟（不能推迟到上课以后）、触发后查看历史。
4. 规则页提供课前提醒设置入口。普通待办保持原规则，关闭浏览器通知后未自定义规则的待办可改用页面内提醒。

后端按当前学期的已确认排课生成未来两周的提醒，支持起止周、单双周及指定周次。重复轮询不重复生成；已触发记录不重放，排课变化、退课和关闭渠道后取消待发送记录。免打扰可将提醒顺延，但顺延后晚于上课时间的课程提醒不生成。

新迁移 `AddClassRemindersAndChannels`：新增用户设置和独立的课程提醒投递表，不把课程课时伪装成待办。Development 启动自动应用；其他环境按下方数据库升级方式执行。旧账号渠道默认保持启用，课前提醒默认关闭，导入课表后可启用。

验证：前端41项通过，ESLint、TypeScript、构建通过；后端134项通过、1项外部pgvector测试跳过。真实HTTP已验证旧SQLite迁移、设置保存、排课生成、幂等、推迟、触发与历史、关闭与重新开启不重放、错误校历拒绝及课程删除清理。浏览器通知调用和授权分支通过模拟浏览器API测试；操作系统通知弹窗仍需用户自行授权后体验。

边界：提醒依赖网页保持打开与浏览器定时器，后台/休眠时可能延迟；离线Web Push与邮件服务尚未接入，不能当成关闭网页后的系统推送。当前节次时间按现有同济节次表（1–11节）计算，日期按北京时间。

## 收藏功能（2026-12-14）

- 课程帖子列表和详情页均提供「收藏 · 数量 / 已收藏 · 数量」按钮，点击「已收藏」可取消；数量为所有账号的收藏总数，操作后同步更新，失败时回滚。
- 在「我的 → 我的收藏」（`/me/favorites`）查看收藏，按收藏时间倒序，每页 10 条，可打开原帖或直接取消收藏。取消末页最后一条后自动返回有效页码。
- 收藏与点赞分别保存，不会互相改变。刷新和重新登录后保留，账号之间互不可见。
- 原帖删除后关联收藏自动清理；退出课程后，其帖子不会继续出现在收藏列表中。
- 后端新增 PostFavorites 表及 AddPostFavorites 迁移。Development 环境重启后端会自动应用；其他环境在 backend 目录运行 `dotnet tool restore --tool-manifest dotnet-tools.json`，再运行 `dotnet tool run dotnet-ef database update --project Genie.Api --startup-project Genie.Api`。需一起更新前后端。
- 前端 37 项测试通过，ESLint、TypeScript、构建通过；后端 125 项通过、1 项外部向量库测试跳过。本地旧 SQLite 已成功迁移，真实 HTTP 和浏览器验证了收藏、刷新保留、我的收藏及取消收藏。

## 本次功能更新与验证（2026-12-13）

- #11：在课程板块顶部输入关键词，按回车或点击「搜索」。搜索仅返回当前所选分区的帖子，切换分区后按同一关键词重新搜索。普通列表和搜索结果均每页 10 条，提供上一页、下一页和页码按钮；切换分区、提交搜索或清空关键词后回到第 1 页。
- #12：帖子卡片和详情均可点赞、取消点赞，展示当前账号的状态和总数。请求期间禁止重复点击，失败时恢复原状态。独立收藏已在 2026-12-14 补齐，见上方说明。
- #13、#14：本人帖子及评论显示删除按钮，确认后删除；删帖后返回课程板块，删评论后更新列表与回复数。管理员不提供删除他人普通内容的入口，与 PR #25 的最新权限边界一致。
- #15：AI 回答提供点踩、举报和确认提示。成功后刷新帖子，由后端决定是否隐藏；同一账号已提交的反馈在刷新后仍显示「已反馈」。人工评论和求助引导不提供此入口。
- #16：进入「我的 → 提醒设置 → 设置」，启用或关闭免打扰，设置开始和结束时间并保存。支持分钟和跨午夜时段，保存失败恢复已保存值。
- 后端只补充前端操作所需的响应字段：帖子和评论的 `authorId`，以及当前账号的 `feedbackSubmitted`；无数据库结构变更，需前后端一起更新。

### 当前边界

- #16 页面内提醒、浏览器通知的开关已补齐；离线Web Push和邮件发送尚未接入。
- #19 课前提醒已通过独立的ClassReminderPlanner补齐，在设置中选择学期，第一教学周周一自动从导入课表的校历获取。
- 继续使用 SQLite。课堂演示可在同一个后端实例下切换账号；每位成员各自启动后端时，各自使用自己的数据库文件。
- #26 管理员页面已随 PR #29 合入，保留管理员角色校验、复核队列与操作流程。

### 验证结果

- 前端 32 项测试通过（新增交互测试覆盖搜索分页与清空、点赞失败回滚与防重复、按作者 ID 控制删除、删除确认与列表更新、AI 反馈状态、免打扰保存与失败恢复）；ESLint 和生产构建通过。
- 后端 121 项通过、1 项外部 pgvector 集成测试跳过；补充作者 ID 和逐用户反馈状态的断言。
- 本地真实 HTTP 联调通过：两账号共享帖子、作者 ID 返回、反馈逐账号持久化、本人删除帖子/评论、拒绝删除他人内容。
- 浏览器实测通过：课程内跨分区搜索、卡片点赞、AI 举报提交、免打扰保存并刷新保留、切换账号后隐藏他人内容的删除入口；检查了帖子详情与设置页的实际显示。

## 验证记录（2026-12-15）

详见[课程排课与首页日程实施及验收记录](../docs/course-scheduling-and-home-agenda.md)，包含八项反馈的复现步骤、预期结果和接口说明。

- 配套后端为 `783ed8e`，需包含 PR #28、#30 和教学周校历迁移。前端 53 项测试通过，后端 `CourseTests` 与 `HomeAgendaTests` 共 48 项通过。
- 隔离 SQLite 库 HTTP 联调通过。验证了同一时段的单双周建课、第 16 周冲突拦截、排课追加与修改删除、两门课程批量退选、首页 1/3/7 天分组与作业筛选。

## 验证记录（2026-12-14）

前端提交 [`0e254fe`](https://github.com/muMukefu/SAD_Genie/commit/0e254fe1aadeff46b82872867b816320135335ab) 通过 ESLint、TypeScript 检查和生产构建。Vitest 共 28 项通过，其中新增 4 项覆盖管理员、学生和旧会话的角色读取，以及复核接口的请求与 404 处理。PR #25 的 `AdminReviewTests` 专项测试 9 项通过。

| 任务 | 验证方式 | 验收结果 |
| --- | --- | --- |
| [#17 个人中心文案](https://github.com/muMukefu/SAD_Genie/issues/17) | 组件渲染 | 「尚未接入的能力」已移除「课表导入」，其余条目保留 |
| [#18 首页课表引导](https://github.com/muMukefu/SAD_Genie/issues/18) | 模拟有课和无课两种状态渲染 | 无课时「导入课表」链接指向 `/courses/import`，有课时显示课程信息并隐藏该链接 |
| [#26 角色与权限](https://github.com/muMukefu/SAD_Genie/issues/26) | 浏览器与 HTTP 联调 | 管理员刷新后仍可访问。学生看不到入口，直达地址返回个人中心，请求队列收到 401 |
| #26 复核流程 | 独立 SQLite 库，初始 13 条示例回答 | 验证了分页、通过、取消和确认驳回、重复处理返回 404、末页回退及空队列提示 |

## 验证记录（2026-12-08）

- 前端 `npm run lint`、`npm run typecheck`、`npm run test`（24 项：JWT、时间、节次、周次过滤、课程板块判定、两类 401、204 空响应）、`npm run build` 全部通过。
- 后端 `dotnet test`：72 项全部通过。
- 课程与导入真接口联调（`genie-frontend-dev.db`）17/17 通过：Pending 建课无板块、确认生成板块且幂等、排课空数组、部分字段编辑、教师/代码清空、ICS multipart 预览（9 门课、含冲突）、只提交选中课程、导入后课表与草稿一致、历史记录、重复导入不重复建课、零课程/空凭据 400、退课 204、最后成员退出级联清理、未选课访问排课 404。
- 浏览器验证通过：课程列表状态徽标 → 待确认课程详情确认 → 出现板块入口；周课表显示周一至周日网格、学期/选周控件与多个课程块；ICS 上传 `tongji_sample.ics` 后出现 9 门可勾选草稿与「确认导入已选 9 门」。
- 教务真实抓取未联调：没有可用 IAM 测试账号，仅验证了空参数 400、UI 流程与失败切换 ICS 的入口；需要授权账号后补记真实学期列表与抓取结果。

### 受阻能力（后端缺陷，前端已按契约实现）

| 能力 | 现象 | 证据 | 影响 |
| --- | --- | --- | --- |
| 编辑已有提醒的待办 `PUT /api/events/{id}` | 返回 500 | `SQLite Error 19: UNIQUE constraint failed: ReminderDeliveries.EventId, UserId, ScheduledTime, Channel`（`ReminderPlanner` 先把旧投递置为 Cancelled，再插入同计划时间新记录） | 有待发送提醒的待办无法保存编辑；无提醒的待办编辑正常（已实测通过）。前端保留完整的编辑表单与整对象提交，待后端修复后无需改动 |

### 尚未接入（文档第 8 节留空项）

- 课表：下一节课倒计时、公开课程搜索。
- 论坛与账号：帖子搜索、点赞收藏、删除评论、AI 评论反馈、自动回帖、邮箱验证码；删帖入口因 DTO 缺少 `authorId`/`canDelete` 而隐藏。
- 提醒：课前规则、单条提前量、免打扰、系统推送；页面关闭后无法保证准点提醒。
- Genie：异步回帖倒计时、评论轮询、撤销反馈等未提供接口的能力。

## 目录结构

```
src/
  app/           入口、路由、会话、Query Provider、错误边界
  api/           统一请求、DTO 类型、各领域 API
  features/      auth / home / courses / todos / boards / genie / reminders / profile / admin
  layouts/       登录前布局、应用布局、移动底栏与桌面导航
  shared/        通用组件、样式变量、时间/节次/标签工具
public/          manifest、Service Worker、PWA 图标
scripts/         PWA 图标生成脚本
```

## 已知注意事项

- 后端仅监听 HTTP `5220`；若改用 HTTPS 或其它端口，请同步修改 `API_PROXY_TARGET`。
- 提醒只在页面可见时投递，属文档约定的首版边界；关闭页面后不会准点触发。
- 多标签页去重为尽力而为：极端并发下仍可能各显示一次。


### 学期与导入校历接口对接

- 新建、修改与导入确认提交数字学期（如 `1`），列表、详情、论坛与提醒显示中文（如“第一学期”），兼容历史中文写法。
- 导入确认 `POST /api/courses/import/ics/confirm` 回传预览响应中的 `firstWeekMonday`。
- 提醒设置按学年、数字学期调用 `GET /api/courses/terms/calendar`，读取 `{ academicYear, semester, firstWeekMonday }`。返回404时提示先导入对应学期课表，不回退到旧账号日期，也不要求手填。
- 后端依赖：`feat/course-features` 分支提交 `14a7ece` 的 TermCalendars 迁移及上述接口，现已随 PR #28 合入 main，并已同步到本分支。
