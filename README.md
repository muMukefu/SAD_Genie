# 一济通

一济通是以个人课表为主线的校园学习生活应用：把课程与周课表、待办与提醒、学习交流区、问答小助手和管理端放在同一个入口，减少在企业微信、学校系统、Canvas 和群聊之间来回切换。

> 课程项目（系统分析与设计，2026–2027 学年第一学期）。产品展示名为“一济通”，仓库名与代码命名空间仍保留 `Genie`。
>
> 完整的功能设想与作业 1 内容见 [项目想法书](docs/Idea_Proposal.md)。

![逻辑架构](docs/diagrams/architecture-logical.png)

## Android 演示版下载

[下载一济通 0.1.1 APK](https://github.com/muMukefu/SAD_Genie/releases/download/android-v0.1.1/YiJiTong-Demo.apk) · [查看版本说明与 SHA-256 校验值](https://github.com/muMukefu/SAD_Genie/releases/tag/android-v0.1.1)

1. 在 Android 7.0 或更高版本的手机上下载并打开 APK。若系统提示，请仅为本次使用的浏览器或文件管理器允许安装，完成后可关闭该权限。
2. 已安装同签名的 0.1.0 演示版时，可直接选择更新。打开一济通，注册或登录演示账号。
3. 如需待办提醒，请允许通知，并按应用提示开启“闹钟和提醒”权限。

手机无需安装 Tailscale。登录和数据同步依赖团队的演示服务器在线，演示数据与开发库隔离。此包沿用旧版调试签名，仅供课程演示，请使用测试数据。

## 功能

- **课表与周视图**：ICS 导入、教务课表抓取、教学周、教师、调课与退课
- **待办与提醒**：DDL 聚合、Hangfire 提醒计划与遗漏校验、站内提醒与 Android 系统通知
- **学习交流区**：学习分享与问题讨论分区、两层楼中楼、点赞收藏举报、全局搜索与 AI 摘要、按收件人隔离的消息
- **问答小助手**：个人课表与待办查询、课程概念问答；模型来源可选学校模型或自备 OpenAI 兼容接口
- **管理端**：举报处理、内容管理、用户管理、操作日志
- **移动端**：PWA 安装到手机主屏幕；Capacitor Android 调试包与课堂体验包

## 技术栈

| 层 | 选型 |
|---|---|
| 前端 | React 18 + TypeScript + Vite（PWA），Capacitor 打包 Android |
| 后端 | ASP.NET Core 8 + Entity Framework Core |
| 数据库 | PostgreSQL 16 + pgvector（团队共享库）；SQLite 仅用于课堂体验包与回退 |
| 后台任务 | Hangfire（提醒生成与遗漏扫描） |
| 认证 | JWT + BCrypt |
| AI | 按用户选择学校模型或自备 OpenAI 兼容接口，失败回退本地处理 |

## 快速开始

前置：.NET 8 SDK、Node.js 22、Docker Desktop（团队 PostgreSQL）。

```powershell
# 1. 启动 PostgreSQL（genie_shared，端口 5432）
.\backend\db\Start-Database.ps1

# 2. 启动后端（默认 http://localhost:5220，接口文档 /swagger）
dotnet run --project backend/Genie.Api

# 3. 启动前端（http://localhost:5173）
cd frontend
npm ci
npm run dev
```

- 使用团队库时，在 `backend/Genie.Api/appsettings.Development.local.json` 设置 `"UseTeamDatabase": true`，口令从 `backend/db/shared.local` 读取，详见 [backend/db/README.md](backend/db/README.md)。
- 无 Docker 时可退回 SQLite：不配置 `GeniePostgres`，后端使用 `appsettings.json` 里的 `Data Source=genie.db`。
- Android 调试包：`cd frontend && npm run android:debug`，构建、课堂体验包与 USB 联调见 [frontend/ANDROID.md](frontend/ANDROID.md)。

## 目录结构

```text
backend/    ASP.NET Core API、EF Core 迁移、测试与数据库脚本
frontend/   React 前端、PWA、Capacitor Android 工程
docs/       SRS、系统设计、最终报告、数据库与接口文档
```

## 文档

- [SRS](docs/SRS.md)
- [系统设计](docs/Design.md)
- [最终提交报告（PDF）](docs/Final_Submission.pdf)
- [数据库设计与 API 接口](docs/数据库设计与API接口.md)
- [Android 构建与联调](frontend/ANDROID.md)
- [项目想法书（作业 1）](docs/Idea_Proposal.md)

## 测试

```powershell
dotnet test backend/Genie.slnx
cd frontend; npm test
```

后端测试需跳过 PostgreSQL 相关用例时可不配置环境变量；前端测试请使用 Node 22，Node 26 下部分用例因缺少全局 `localStorage` 会失败。

## 说明

课程项目，未做开源授权。演示时后端运行在团队的一台个人电脑上，电脑端与手机端访问同一后端。
