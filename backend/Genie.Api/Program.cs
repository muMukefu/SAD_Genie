using System.Text;
using System.Text.Json.Serialization;
using Genie.Api.Data;
using Genie.Api.Enums;
using Genie.Api.Middleware;
using Genie.Api.Models;
using Genie.Api.Services;
using Genie.Api.Services.Genie;
using Genie.Api.Services.Search;
using Genie.Api.Services.Ics;
using Genie.Api.Services.Fetch;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Hangfire;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
if (builder.Environment.IsDevelopment())
{
    // 本机配置覆盖共享默认值，仍允许环境变量和命令行覆盖。
    var sources = builder.Configuration.Sources;
    var defaults = sources.OfType<Microsoft.Extensions.Configuration.Json.JsonConfigurationSource>()
        .First(s => s.Path == "appsettings.Development.json");
    sources.Insert(sources.IndexOf(defaults) + 1, new Microsoft.Extensions.Configuration.Json.JsonConfigurationSource
    {
        Path = "appsettings.Development.local.json", Optional = true, ReloadOnChange = true,
        FileProvider = builder.Environment.ContentRootFileProvider
    });
}
builder.Services.AddHttpContextAccessor();

// Windows 非管理员环境下默认 EventLog Provider 可能导致请求失败，统一使用控制台/调试日志。
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

var dataProtectionKeysPath = builder.Configuration["DataProtection:KeysPath"]
    ?? Path.Combine(builder.Environment.ContentRootPath, ".keys");
Directory.CreateDirectory(dataProtectionKeysPath);
builder.Services.AddDataProtection()
    .SetApplicationName("Genie.Api")
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysPath));

// 默认使用 SQLite，可通过配置切换到 PostgreSQL。
var postgres = builder.Configuration.GetConnectionString("GeniePostgres");
var useTeamDatabase = builder.Environment.IsDevelopment()
    && builder.Configuration.GetValue<bool>("UseTeamDatabase")
    && string.IsNullOrWhiteSpace(postgres)
    && Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection") == null;
if (useTeamDatabase)
{
    postgres = new NpgsqlConnectionStringBuilder
    {
        Host = "127.0.0.1", Database = "genie_shared", Username = "genie_shared",
        Password = File.ReadAllText(Path.Combine(builder.Environment.ContentRootPath, "../db/shared.local")).Trim()
    }.ConnectionString;
}
if (!string.IsNullOrWhiteSpace(postgres))
    builder.Services.AddDbContext<GenieDbContext, PostgresContext>(options => options.UseNpgsql(postgres));
else
    builder.Services.AddDbContext<GenieDbContext>(options =>
        options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// Hangfire：后台任务调度。
// 开发期用内存存储（进程重启丢失，MVP 够用）；切 PostgreSQL 后换 .UsePostgreSqlStorage(...) 实现持久化。
builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UseInMemoryStorage());
var runJobs = builder.Configuration.GetValue("RunJobs", string.IsNullOrWhiteSpace(postgres));
if (runJobs) builder.Services.AddHangfireServer();

// 注册业务服务
builder.Services.AddScoped<IPasswordHasher, PasswordHasher>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<ICourseService, CourseService>();
builder.Services.AddScoped<ITodoService, TodoService>();
builder.Services.AddScoped<IReminderPlanner, ReminderPlanner>();
builder.Services.AddScoped<IReminderService, ReminderService>();
builder.Services.AddScoped<IReminderSweepService, ReminderSweepService>();
builder.Services.AddScoped<IHomeService, HomeService>();
builder.Services.AddScoped<IGenieIntentClassifier, RuleBasedGenieIntentClassifier>();
builder.Services.AddScoped<IGenieQueryService, GenieQueryService>();
builder.Services.AddScoped<ICourseMatcher, CourseMatcher>();
builder.Services.AddScoped<IConceptRetriever, KeywordConceptRetriever>();
builder.Services.AddScoped<IConfidenceCalculator, WeightedConfidenceCalculator>();
builder.Services.AddScoped<IAnswerGenerator, ExtractiveAnswerGenerator>();
var externalChat = builder.Configuration.GetValue<bool>("Genie:Model:EnableChat");
var vectorSearch = builder.Configuration.GetValue<bool>("Genie:Vector:Enabled");
if (externalChat || vectorSearch)
{
    var model = builder.Configuration.GetSection("Genie:Model").Get<GenieModelOptions>() ?? new GenieModelOptions();
    model.Validate();
    if (externalChat && string.IsNullOrWhiteSpace(model.ChatDeployment))
        throw new InvalidOperationException("启用 Genie LLM 时必须设置 Genie:Model:ChatDeployment。");
    if (vectorSearch && string.IsNullOrWhiteSpace(model.EmbeddingDeployment))
        throw new InvalidOperationException("启用 Genie 向量检索时必须设置 Genie:Model:EmbeddingDeployment。");

    builder.Services.AddSingleton(model);
    builder.Services.AddHttpClient(GenieModelClient.ClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Services.AddScoped<GenieModelClient>();
    builder.Services.AddScoped<IGenieChatCompletion>(services => services.GetRequiredService<GenieModelClient>());
}

if (externalChat)
    builder.Services.AddKeyedScoped<IAnswerGenerator, ExternalGenieAnswerGenerator>(GenieAgentJob.GeneratorKey);
else
    builder.Services.AddKeyedScoped<IAnswerGenerator, ExtractiveAnswerGenerator>(GenieAgentJob.GeneratorKey);

if (vectorSearch)
{
    var connectionString = useTeamDatabase ? postgres : builder.Configuration.GetConnectionString("GenieVector");
    if (string.IsNullOrWhiteSpace(connectionString))
        throw new InvalidOperationException("启用 Genie 向量检索时必须设置 ConnectionStrings:GenieVector。");

    builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
    builder.Services.AddSingleton<PgvectorEmbeddingStore>();
    builder.Services.AddScoped<KeywordConceptRetriever>();
    builder.Services.AddScoped<IGenieEmbeddingClient>(services => services.GetRequiredService<GenieModelClient>());
    builder.Services.AddKeyedScoped<IConceptRetriever, PgvectorConceptRetriever>(GenieAgentJob.GeneratorKey);
}
else
{
    builder.Services.AddKeyedScoped<IConceptRetriever, KeywordConceptRetriever>(GenieAgentJob.GeneratorKey);
}
builder.Services.AddScoped<AiReplyPlanner>();
builder.Services.AddScoped<AiReplyGenerator>();
builder.Services.AddScoped<AiCredentials>();
builder.Services.AddHttpClient("CustomAi", client => client.MaxResponseContentBufferSize = 65536)
    .RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(CustomAiClient.Handler);
builder.Services.AddScoped<CustomAiClient>();
builder.Services.AddScoped<GenieAgentJob>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<GenieAgentSweepJob>();
builder.Services.AddScoped<GenieCommentFeedbackService>();
builder.Services.AddScoped<GenieAgentStatsService>();
builder.Services.AddScoped<GenieChatModelClient>();
builder.Services.AddScoped<IConceptQaService, ConceptQaService>();
builder.Services.AddScoped<IBoardService, BoardService>();
builder.Services.AddScoped<CommunitySearchService>();
builder.Services.AddSingleton<SearchSummaryCache>();
builder.Services.AddScoped<PostFavoriteService>();
builder.Services.AddScoped<IAdminReviewService, AdminReviewService>();
builder.Services.AddScoped<ModerationService>();
builder.Services.AddScoped<IIcsParser, IcsParser>();

// 学号密码一键抓取同济教务课表（design 功能①主路径）：会话内存缓存 24h，密码不落盘
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<TongjiAuthClient>();
builder.Services.AddSingleton<TongjiScheduleClient>();
builder.Services.AddScoped<IScheduleFetcher, ScheduleFetcher>();

// 提醒遗漏校验由 Hangfire 循环任务 reminder-sweep 调度，注册见下方 Build() 之后。

// 配置 JWT 认证
var jwtKey = builder.Configuration["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key 未配置");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey))
        };
    });
builder.Services.AddAuthorization();

// 控制器
builder.Services.AddControllers()
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        if (allowedOrigins.Length > 0)
            policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod();
    });
});
builder.Services.AddHealthChecks();

// 添加 Swagger/OpenAPI 服务（.NET 8 用 Swashbuckle）
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    // JWT Bearer 安全定义（让 Swagger UI 右上角出现 Authorize 按钮）
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "输入: Bearer {token}"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            Array.Empty<string>()
        }
    });
});

var teamHost = builder.Configuration["Team:Host"];
if (teamHost != null)
{
    if (!TeamAccess.ValidAddress(teamHost) || string.IsNullOrEmpty(postgres) ||
        builder.Environment.IsDevelopment() || jwtKey.Length < 40 || jwtKey.Contains("Dev-Only"))
        throw new InvalidOperationException("Invalid team host configuration");
    if (builder.Configuration.GetValue<bool>("Team:MobileOnly"))
        builder.WebHost.UseUrls($"https://{teamHost}:5443");
    else
    {
        builder.WebHost.UseUrls($"http://{teamHost}:5080");
        builder.Services.AddHostedService<TeamAccess>();
    }
}
var classroom = builder.Environment.IsEnvironment("Classroom");
if (classroom)
{
    builder.Services.ConfigureHttpJsonOptions(o =>
        o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    if (!string.IsNullOrEmpty(postgres) || teamHost != null || externalChat || vectorSearch || runJobs ||
        builder.Configuration.GetConnectionString("DefaultConnection") != "Data Source=classroom.db" ||
        jwtKey.Length < 40 || jwtKey.Contains("Dev-Only"))
        throw new InvalidOperationException("Classroom requires isolated settings.");
    builder.WebHost.UseUrls("http://127.0.0.1:5197");
    builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 1024 * 1024);
}
var app = builder.Build();
if (classroom) await Genie.Api.Classroom.ConfigureAsync(app);
if (teamHost != null)
{
    var peers = builder.Configuration["Team:ApiPeers"]!.Split(',', StringSplitOptions.TrimEntries);
    if (!peers.All(TeamAccess.ValidAddress)) throw new InvalidOperationException("Invalid API peer");
    app.Use(async (context, next) =>
    {
        var peer = context.Connection.RemoteIpAddress?.ToString();
        if (peer != teamHost && !peers.Contains(peer))
        {
            context.Response.StatusCode = 403;
            return;
        }
        await next();
    });
}

// 开发环境启动时自动应用迁移：避免本地 genie.db 与模型不一致（新拉代码后无需手动 dotnet ef database update）。
if (app.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(postgres))
{
    using var migrationScope = app.Services.CreateScope();
    var sp = migrationScope.ServiceProvider;
    sp.GetRequiredService<GenieDbContext>().Database.Migrate();

    // C11：开发环境按配置白名单种 / 提升管理员（幂等，仅 Development；生产不种）。
    // 真实口令放在 appsettings.Development.local.json 或环境变量中。
    var adminEmails = builder.Configuration.GetSection("Admin:Emails").Get<string[]>() ?? Array.Empty<string>();
    if (adminEmails.Length > 0)
    {
        var seedDb = sp.GetRequiredService<GenieDbContext>();
        var hasher = sp.GetRequiredService<IPasswordHasher>();
        var defaultPassword = builder.Configuration["Admin:DefaultPassword"];
        var changed = false;
        foreach (var raw in adminEmails)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var email = raw.Trim().ToLowerInvariant();
            var admin = seedDb.Users.FirstOrDefault(user => user.Email == email);
            if (admin == null)
            {
                if (string.IsNullOrWhiteSpace(defaultPassword)) continue;
                seedDb.Users.Add(new User
                {
                    Email = email,
                    PasswordHash = hasher.Hash(defaultPassword),
                    Nickname = email.Split('@')[0],
                    Role = UserRole.Admin
                });
                changed = true;
            }
            else if (admin.Role != UserRole.Admin)
            {
                admin.Role = UserRole.Admin;
                changed = true;
            }
        }
        if (changed) seedDb.SaveChanges();
    }
}

// 开发环境启用 Swagger UI
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
    // Hangfire 任务看板：/hangfire（生产环境需加鉴权，MVP 仅开发期开放）
    app.UseHangfireDashboard("/hangfire");
}

if (teamHost == null && !classroom) app.UseHttpsRedirection();
app.UseMiddleware<ExceptionHandlingMiddleware>();
if (!classroom) app.UseCors();

// 认证 & 授权（顺序：Authentication 必须在 Authorization 之前）
app.UseAuthentication();
app.UseAuthorization();

// 映射控制器路由
app.MapControllers();
app.MapHealthChecks("/health");

// 注册 Hangfire 定时任务：提醒遗漏校验（默认每 5 分钟，Reminder:SweepIntervalMinutes 可配置）。
// 必须在 app.Build() 之后、通过 DI 获取 IRecurringJobManager 注册——
// 不能用静态 RecurringJob.AddOrUpdate，否则会在 JobStorage 初始化前调用导致启动崩溃。
// 用泛型重载 AddOrUpdate<T>，Hangfire 执行时会自动建 scope 解析 scoped 服务，不捕获任何局部变量。
if (runJobs)
using (var scope = app.Services.CreateScope())
{
    var recurring = scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
    var sweepMinutes = builder.Configuration.GetValue("Reminder:SweepIntervalMinutes", 5);
    var cron = $"*/{Math.Clamp(sweepMinutes, 1, 60)} * * * *";
    recurring.AddOrUpdate<IReminderSweepService>("reminder-sweep",
        service => service.SweepAsync(CancellationToken.None),
        cron);
    if (GenieAgentJob.IsEnabled(app.Configuration))
    {
        await scope.ServiceProvider.GetRequiredService<AiReplyPlanner>()
            .RestoreInMemoryQueueAsync(app.Lifetime.ApplicationStopping);
        recurring.AddOrUpdate<GenieAgentSweepJob>("genie-agent-sweep",
            service => service.SweepAsync(CancellationToken.None),
            "*/5 * * * *");
    }
}

app.Run();
