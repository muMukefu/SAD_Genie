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
| `/home` | 今日课表参考（`nextClass`）、今天安排、未来 7 天作业、入口卡片 |
| `/courses`、`/courses/new` | 我的课程（本地搜索）、手动创建课程 |
| `/todos`、`/todos/new`、`/todos/:id`、`/todos/:id/edit` | 待办列表（类型/状态筛选）、新建、详情、个人待办编辑 |
| `/boards`、`/boards/:boardId`、`/boards/:boardId/new`、`/posts/:postId` | 课程板块入口、分区与分页、发帖、帖子详情与评论 |
| `/genie` | Genie 同步查询、来源、置信度、赞/踩反馈 |
| `/me`、`/me/reminders` | 登录信息与退出、待发送提醒、规则、历史 |

根路径跳转 `/home`；未知路由显示应用内 404。未登录访问业务页面会跳回登录并保留站内目标。

## 实现说明

- **请求层**：统一 `fetch` 封装，自动附加 `Authorization: Bearer`；归一化 ProblemDetails、`{message}`、字段 `errors` 与空响应体；204 视为空响应。401 会清理会话与查询缓存。
- **会话**：JWT 存于当前标签页 `sessionStorage`，按 `exp` 校验过期；退出清除会话与全部查询缓存。
- **首页 7 天作业**：调用 `GET /api/events?type=Assignment&status=Published&from&to`，在前端按 `dueTime` 过滤 `[now, now+7d)` 半开区间、排除缺少 `dueTime` 的条目并升序排列。`nextClass` 仅按节次展示「今日课表参考」，节次→时间由 `src/shared/lib/periods.ts` 映射。
- **时间**：表单把本地输入按 `+08:00` 序列化；首页与 Genie 显式传 `tzOffsetMinutes=480`。
- **待办权限**：首版仅「个人」待办提供完成、编辑、删除；校园讲座提供订阅/退订；课程与校园共享事项只读（DTO 未返回创建者标识）。
- **提醒**：页面可见时每分钟同步 `pending`；到点 15 分钟内的投递以站内横幅显示并回传 `triggered`，失败可重试，404 刷新清单；按用户 + 投递 ID 在 `localStorage` 去重（尽力避免多标签页重复）；规则按类型整组替换。
- **PWA**：`public/manifest.webmanifest`、192/512 图标与 `public/sw.js`。离线仅展示应用壳与断网状态，`/api` 一律走网络。Service Worker 仅在生产构建注册。

## 生产部署

- 执行 `npm run build`，将 `dist/` 交给静态服务器或反向代理托管。
- 将同源 `/api` 转发到后端并保留前缀；其余已实现前端深链回退到 `index.html`，同时透传 API 自身状态码。
- PWA 安装需 HTTPS 或 `localhost`；首次加载后应用壳可离线打开，API 请求不缓存。

## 验证记录（2026-11-30）

- `npm ci`、`npm run lint`、`npm run typecheck`、`npm run test`（19 项，含业务 401 不登出、204 空响应、时间窗口与节次映射）、`npm run build` 全部通过。
- 真实后端联调（经 Vite 代理 `http://localhost:5173/api`）24 项中 23 项通过：认证与 401、建课、待办增删改查/完成、7 天窗口边界、首页时间线、论坛发帖/分页/评论、Genie 查询与反馈、提醒 pending/snooze/规则替换/日志、课程事件隔离、业务 401「请先加入该课程」。
- 浏览器验证通过：登录 → 首页展示「今日课表参考」与未来 7 天作业；待办列表 → 详情操作入口；课程板块 → 学习问答 → 帖子评论可见。

### 受阻能力（后端缺陷，前端已按契约实现）

| 能力 | 现象 | 证据 | 影响 |
| --- | --- | --- | --- |
| 编辑已有提醒的待办 `PUT /api/events/{id}` | 返回 500 | `SQLite Error 19: UNIQUE constraint failed: ReminderDeliveries.EventId, UserId, ScheduledTime, Channel`（`ReminderPlanner` 先把旧投递置为 Cancelled，再插入同计划时间新记录） | 有待发送提醒的待办无法保存编辑；无提醒的待办编辑正常（已实测通过）。前端保留完整的编辑表单与整对象提交，待后端修复后无需改动 |

### 尚未接入（按文档第 8 节留空）

- 课表：真实周课表、下一节课倒计时、ICS/教务导入、导入历史、课程确认/编辑/删除、公开课程搜索。
- 论坛与账号：帖子搜索、点赞收藏、删除评论、AI 评论反馈、自动回帖、邮箱验证码；删帖入口因 DTO 缺少 `authorId`/`canDelete` 而隐藏。
- 提醒：课前规则、单条提前量、免打扰、系统推送；页面关闭后无法保证准点提醒。
- Genie：异步回帖倒计时、评论轮询、撤销反馈等未提供接口的能力。

## 目录结构

```
src/
  app/           入口、路由、会话、Query Provider、错误边界
  api/           统一请求、DTO 类型、各领域 API
  features/      auth / home / courses / todos / boards / genie / reminders / profile
  layouts/       登录前布局、应用布局、移动底栏与桌面导航
  shared/        通用组件、样式变量、时间/节次/标签工具
public/          manifest、Service Worker、PWA 图标
scripts/         PWA 图标生成脚本
```

## 已知注意事项

- 后端仅监听 HTTP `5220`；若改用 HTTPS 或其它端口，请同步修改 `API_PROXY_TARGET`。
- 提醒只在页面可见时投递，属文档约定的首版边界；关闭页面后不会准点触发。
- 多标签页去重为尽力而为：极端并发下仍可能各显示一次。
