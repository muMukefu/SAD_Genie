# Genie 本机共享库

已有团队库的组员直接看下方「Tailscale 联调」。以下命令供主机在项目根目录使用。
先打开 Docker Desktop。新建数据卷时还需按「后续开发」为三个库分别应用迁移，
并向 genie_shared 授予业务表读写和序列使用权限，再启动后端。

```powershell
.\backend\db\Start-Database.ps1
dotnet run --project backend/Genie.Api
```

主机使用共享库调试时，在 Genie.Api/appsettings.Development.local.json 设置顶层字段
`"UseTeamDatabase": true`。开发环境从 db/shared.local 读取口令，连接
127.0.0.1:5432 的 genie_shared。启用向量检索时也使用该库。旧向量缓存独立保留。
不要提交或分享 .local、.db、.keys 或开发配置。数据卷为 genie-team_data，
停止服务用 `docker compose -f backend/db/compose.yaml stop`，保留卷及所有口令。

## 数据与回退

before-postgres.db 是原库一致性快照，staging.db 是升级后的导入副本。
原始 Genie.Api/genie.db 仍在。首次导入已完成，无需重跑。
工具在 backend/db 目录通过 `dotnet run --project Import` 运行，仅适用于空业务库。
先用管理员应用结构迁移，再在事务中授权、导入、比对字段，提交后用应用角色复查。
时间戳按微秒比较，DateTimeOffset 统一为 UTC，DateTime 保留原时钟值。

回退时先停止 API。若 PostgreSQL 已有新增数据，先备份并对账，切换不会自动复制数据。
将 UseTeamDatabase 改为 false，清除环境中的 ConnectionStrings__GeniePostgres，
将 ConnectionStrings__DefaultConnection 指向 staging.db 的新副本（绝对路径，
格式为 Data Source=完整路径），重启 API。开发模式会自动升级 SQLite。

## 后续开发

其他机器默认使用 SQLite。显式设置 ConnectionStrings__GeniePostgres 可指定其他
PostgreSQL 库，此时向量库仍由 ConnectionStrings__GenieVector 指定。
本机测试脚本显式设置 ConnectionStrings__DefaultConnection 时会跳过 UseTeamDatabase。
PostgreSQL 模式不会自动迁移或提升开发管理员。两个个人库已初始化业务表。

在 backend/Genie.Api 下运行 EF 命令，明确选择上下文。模型变更后分别生成并审核两套迁移。

```powershell
dotnet ef migrations add ChangeName -c GenieDbContext -o Migrations
dotnet ef migrations add ChangeName -c PostgresContext -o PostgresMigrations
```

由主机负责人将 GENIE_PG_MIGRATION 临时设为目标库的管理连接串，确认备份和目标库后执行
`dotnet ef database update -c PostgresContext`。检查新表权限并按需授权，随后清除该变量。
## Tailscale 联调

在项目根目录运行。以下 IP 是示例，请替换为主机和后端组员各自的 `tailscale ip -4` 结果。
主机开 Docker Desktop 和 Tailscale 后执行

```powershell
.\backend\db\Start-Team.ps1 -TeamIP 100.100.10.1 -BackendIP 100.100.10.2
```

团队服务运行发布版，使用独立 JWT 密钥、共享库和一份 Hangfire 工作进程。
重启或更新前用 `Get-Process Genie.Api | Select-Object Id,Path` 确认路径为
backend/db/bin/team/Genie.Api.exe，再用 Stop-Process -Id 加对应进程号停止。
代码更新后先执行 `dotnet publish backend/Genie.Api -c Release -o backend/db/bin/team`。
关闭团队服务也会关闭 15432 转发。数据库容器保留在本机 5432。

两人日常开发运行以下命令中的一条。个人库关闭后台任务，涉及提醒的联调请使用公共 API。

```powershell
# 主机使用 genie_dev_01
.\backend\db\Start-Developer.ps1
# 队友使用 genie_dev_02，需先将单独取得的 dev02.local 放在 backend/db/ 下
.\backend\db\Start-Developer.ps1 -TeamIP 100.100.10.1
```

队友可用 `Invoke-RestMethod http://100.100.10.1:5080/health` 检查 API，
用 `Test-NetConnection 100.100.10.1 -Port 15432` 初测 TCP。只有实际登录数据库才证明授权成功。
数据库入口按对端地址过滤，登录权限由 PostgreSQL 角色控制。只单独安全传递 dev02.local。
前端成员先接受设备共享，主机重启脚本时追加 -FrontendIP 参数，多个地址用逗号分隔。
前端成员在 frontend 目录设置 `$env:API_PROXY_TARGET='http://100.100.10.1:5080'` 后运行
`npm run dev`，保留 /api 相对路径。API 和数据库入口仅用于 Tailscale。

## 学习交流区迁移 #52

停止旧版本 API 和任务进程，核对目标库。开发环境 SQLite 会在启动时自动升级，须在**启动新版之前**备份。SQLite 可用 `sqlite3 genie.db ".backup 'before-52.db'"`。PostgreSQL 可用 `pg_dump -Fc --file=before-52.dump`，由 libpq 环境变量指定目标。将备份放在仓库外，按原库的权限保管并验证可恢复性。

在 `backend/Genie.Api` 下按数据库类型选择一条命令。SQLite 使用 `ConnectionStrings__DefaultConnection` 或默认的 `genie.db`，PostgreSQL 使用 `GENIE_PG_MIGRATION`。

```powershell
dotnet ef database update RemoveForumAutomation --context GenieDbContext
dotnet ef database update RemoveForumAutomation --context PostgresContext
```

迁移按旧标记及作者类型物理删除模型评论和引导，清除相关消息、举报副本及专属任务和反馈数据。人工回复保留正文，已删除的引用目标置空。迁移保留普通系统消息、人工评论的隐藏状态、模型凭据、每日用量及独立问答记录。检查评论与回复计数、搜索摘要、问答和提醒，再部署匹配的前端。

将命令中的 `RemoveForumAutomation` 换为 `ForumActivityRecipient` 可回滚表结构。**结构回滚无法恢复删除的数据**。需要恢复旧内容时，从迁移前备份还原整库。
