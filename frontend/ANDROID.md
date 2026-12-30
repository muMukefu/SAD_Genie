# 一济通 Android 调试版

包名为 `com.yijitong.campus`，最低 Android 7.0。网页资源随 APK 一起分发，手机不需要访问 Vite。登录、课表、社区和问答仍依赖 API。

## Windows 构建

在 frontend 目录执行。使用 Node 22、JDK 21 和 Android SDK 36，安装 Build Tools 35.0.0 和 Platform Tools。设置 JAVA_HOME 与 ANDROID_HOME。Gradle 使用项目自带的 wrapper。

```powershell
npm.cmd ci
npm.cmd run android:debug
```

输出位于 `android/app/build/outputs/apk/debug/app-debug.apk`。编辑前端后需重新执行构建。仅需同步到 Android Studio 时可执行 `npm.cmd run android:sync`。

## 课堂体验包

在 frontend 目录新开 PowerShell 窗口，替换示例地址为课堂服务的 HTTPS 地址。构建后关闭该窗口，避免环境变量影响普通版本。

```powershell
$env:VITE_CLASSROOM = 'true'
$env:VITE_API_BASE_URL = 'https://example.org/api'
npm.cmd run android:sync
if ($LASTEXITCODE -ne 0) { throw 'Android 同步失败' }
Set-Location android
.\gradlew.bat assembleDebug -PclassroomDemo
```

体验包使用独立包名 `com.yijitong.campus.demo`。后端需使用 Classroom 环境，使用独立工作目录和 SQLite 连接串 `Data Source=classroom.db`，禁用 PostgreSQL、团队主机、外部对话、向量检索及后台任务，单独配置随机 JWT 密钥（至少 40 字符），并允许来源 `https://localhost`。服务监听 `127.0.0.1:5197`，首次启动自动迁移并添加示例帖子。请勿将体验库和密钥提交到仓库。

## USB 联调

在仓库根目录的一个 PowerShell 窗口启动后端，额外允许 Android WebView 的来源。请确认后端使用预期的开发数据库。

```powershell
$env:Cors__AllowedOrigins__1 = 'https://localhost'
dotnet run --project backend/Genie.Api --launch-profile http
```

在手机打开 USB 调试，连接电脑并确认授权。在仓库根目录打开第二个 PowerShell 窗口，使用 Android SDK 的 adb。

```powershell
$env:Path = "$env:ANDROID_HOME\platform-tools;$env:Path"
adb.exe devices
adb.exe reverse tcp:5220 tcp:5220
adb.exe install -r frontend/android/app/build/outputs/apk/debug/app-debug.apk
```

调试包默认访问手机回环地址 http://127.0.0.1:5220/api，USB 断开重连后可能需要再次运行 reverse。调试网络策略仅放行该回环地址的明文流量。如需脱离电脑使用，构建前把 VITE_API_BASE_URL 设为手机可达的 HTTPS 接口地址（含 /api），服务端同时允许 https://localhost。不要把密码或密钥写进前端变量。

Android 包不注册网页 Service Worker，也不显示浏览器安装邀请。当前阶段仅提供调试签名，尚未接入长期登录或离线业务数据。

## 提醒验收

1. 在「我的 → 提醒 → 设置」允许手机通知，确认系统允许横幅、声音与锁屏显示。若出现精确定时入口，可授权以减少延迟。
2. 点击「1 分钟后测试通知」并锁屏。该按钮只测试 Android 系统通道，即使留在前台也发送系统通知，重复点击会重置计时。
3. 在「规则」为自定义待办添加提前 1 分钟的手机系统通知并保存，再新建 3 分钟后截止的待办。确认在「待发送」可见。前台应弹窗，可查看详情、稍后提醒或确认。另建一条，在后台验证系统通知和点击跳转。
4. 修改、完成或删除待办，等同步完成后确认旧时间不再通知。启用课前提醒需已导入校历并选择学期和手机系统通知。只选页面内提醒的规则不会安排系统通知。
5. 手机只安排已经同步的计划，课表按未来两周滚动同步。已发出的系统通知在同一账号下次同步时回传。主动退出登录、切换账号会清理手机计划。进程结束后可能需要重新登录，临时访客无法恢复原账号。

Android 使用项目内 Capacitor 插件与 AlarmManager。未获精确定时权限时使用非精确定时，省电模式可能推迟提醒。强行停止应用后需重新打开并同步。手机重启后接收开机广播恢复计划，需在目标设备上验证厂商后台策略。
