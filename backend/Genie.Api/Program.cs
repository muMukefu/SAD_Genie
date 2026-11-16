using System.Text;
using System.Text.Json.Serialization;
using Genie.Api.Data;
using Genie.Api.Middleware;
using Genie.Api.Services;
using Genie.Api.Services.Genie;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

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

// 注册数据库上下文（SQLite）
builder.Services.AddDbContext<GenieDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

// 注册业务服务
builder.Services.AddScoped<IPasswordHasher, PasswordHasher>();
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<ICourseService, CourseService>();
builder.Services.AddScoped<ICampusEventService, CampusEventService>();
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
builder.Services.AddScoped<IConceptQaService, ConceptQaService>();
builder.Services.AddScoped<IBoardService, BoardService>();

// 提醒遗漏校验后台任务（默认每 5 分钟）
builder.Services.AddHostedService<ReminderSweepJob>();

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

var app = builder.Build();

// 开发环境启用 Swagger UI
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseCors();

// 认证 & 授权（顺序：Authentication 必须在 Authorization 之前）
app.UseAuthentication();
app.UseAuthorization();

// 映射控制器路由
app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
