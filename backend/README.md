# Genie 后端基础框架

当前基础版本已将个人课程/DDL模型升级为：

- `CourseOffering + Enrollment`：共享课程与用户选课关系；
- `CampusEvent`：统一承载作业、考试、讲座、调课和个人任务；
- `EventSubscription`：用户订阅课程或校园事件；
- `ReminderRule + ReminderDelivery`：提醒规则与投递记录；
- Controller / Service / Data 三层结构。

## 本地启动

```powershell
cd backend\Genie.Api
dotnet restore
dotnet tool restore
dotnet tool run dotnet-ef database update
dotnet run
```

接口调试示例见 `Genie.Api/Genie.Api.http`，Swagger 在开发环境启用。

## 当前边界

- 目前使用 SQLite，面向开发和小规模内测；
- 后端负责生成提醒计划，实际手机本地通知由后续 Capacitor 前端注册；
- Genie 问答、通知后台任务和外部课表/讲座数据适配器尚未接入；
- 注册暂不限制校园邮箱，模型已预留 `StudentId` 和 `IdentityStatus`。
