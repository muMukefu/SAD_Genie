# Genie 后端基础框架

当前基础版本已将个人课程/DDL模型升级为：

- `CourseOffering + Enrollment`：共享课程与用户选课关系；
- `CampusEvent`：统一承载作业、考试、讲座、调课和个人任务；
- `EventSubscription`：订阅仅用于校园讲座；课程事件面向全体选课学生；
- `ReminderRule + ReminderDelivery`：提醒规则与投递记录；
- `ReminderSweepJob`：每 5 分钟后台遗漏校验（幂等）；
- Controller / Service / Data 三层结构。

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
后加入补发、调课立即提醒、自定义规则重建。

## 当前边界

- 目前使用 SQLite，面向开发和小规模内测；DateTimeOffset 范围比较与排序在内存完成，切换 PostgreSQL 后可下推；
- 后端负责生成提醒计划与遗漏校验，实际手机本地通知由后续 Capacitor 前端注册；
- Genie 问答（结构化检索 + RAG 概念问答）、课表 ICS/URP 导入和讲座数据适配器尚未接入；
- 注册暂不限制校园邮箱，模型已预留 `StudentId` 和 `IdentityStatus`；
- 首页"下一节课"仅给出节次，节次→时间映射由前端节次表完成，周次奇偶校验待配置学期开始周后支持。
