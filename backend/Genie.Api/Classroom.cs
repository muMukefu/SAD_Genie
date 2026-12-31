using System.Threading.RateLimiting;
using Genie.Api.Data;
using Genie.Api.DTOs.Auth;
using Genie.Api.Enums;
using Genie.Api.Models;
using Genie.Api.Services;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;

namespace Genie.Api;

internal static class Classroom
{
    internal static bool IsUrpAction(ControllerActionDescriptor? action) =>
        action is { ControllerName: "Courses", ActionName: "FetchFromUrp" or "FetchTerms" };

    internal static bool IsBlocked(ControllerActionDescriptor? action, bool showcase, string method) =>
        action?.ControllerName == "Admin" ||
        // Showcase uses authenticated accounts. Only reviewed actions may reach
        // ManagementController, which checks live admin roles except for submitting reports.
        (action?.ControllerName == "Management" && (!showcase || action.ActionName is not
            ("Report" or "Overview" or "Users" or "Reports" or "ContentList" or "Actions"
             or "ChangeUser" or "Decide" or "Remove"))) ||
        (action?.ControllerName == "Auth" && (!showcase || action.ActionName is not ("Register" or "Login"))) ||
        (action?.ControllerName == "AiPreferences" && !HttpMethods.IsGet(method)) ||
        (!showcase && IsUrpAction(action)) || action?.ActionName == "Trigger";

    internal static async Task ConfigureAsync(WebApplication app, bool showcase)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GenieDbContext>();
        await db.Database.MigrateAsync();
        if (!await db.Posts.AnyAsync())
        {
            var author = new User { Email = $"sample-{Guid.NewGuid():N}@example.invalid", Nickname = "课程助教",
                PasswordHash = scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Hash(Guid.NewGuid().ToString()) };
            db.Users.Add(author);
            await db.SaveChangesAsync();
            var boards = scope.ServiceProvider.GetRequiredService<IBoardService>();
            await boards.PublishAsync(author.Id, new() { Title = "数据库实验 DDL 前的检查清单", Zone = PostZone.Casual,
                Content = "先在空库运行建表脚本，再测试插入、查询和回滚。报告里附上复现步骤。" }, default);
            await boards.PublishAsync(author.Id, new() { Title = "作业截止前，怎样分配小组任务？", Zone = PostZone.Casual,
                Content = "我们把接口、页面和验收分开认领，提前一天交换测试。你们怎么安排？" }, default);
        }

        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".apk"] = "application/vnd.android.package-archive";
        types.Mappings[".webmanifest"] = "application/manifest+json";
        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = types });
        app.UseRouting();
        app.UseCors();
        static FixedWindowRateLimiter Limit(int count) => new(new FixedWindowRateLimiterOptions {
            Window = TimeSpan.FromMinutes(1), PermitLimit = count, QueueLimit = 0 });
        var guests = Limit(30);
        var calls = Limit(1200);
        var writes = Limit(180);
        app.Use(async (ctx, next) =>
        {
            var action = ctx.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
            if (IsBlocked(action, showcase, ctx.Request.Method) ||
                ctx.Request.Path.StartsWithSegments("/api/genie/trigger"))
            {
                ctx.Response.StatusCode = 403;
                return;
            }
            using var lease = (action?.ControllerName == "Auth" || ctx.Request.Path.StartsWithSegments("/api/demo/guest") ? guests :
                HttpMethods.IsGet(ctx.Request.Method) ? calls : writes).AttemptAcquire();
            if (!lease.IsAcquired) { ctx.Response.StatusCode = 429; return; }
            await next();
        });
        if (!showcase) app.MapPost("/api/demo/guest", async (GenieDbContext database, ITokenService tokens, IPasswordHasher hasher) =>
        {
            if (await database.Users.CountAsync() >= 500) return Results.StatusCode(429);
            var id = Guid.NewGuid().ToString("N");
            var user = new User { Email = $"guest-{id}@example.invalid", Nickname = "同学" + id[..6],
                PasswordHash = hasher.Hash(Guid.NewGuid().ToString()) };
            database.Users.Add(user);
            await database.SaveChangesAsync();
            return Results.Ok(new AuthResponse { UserId = user.Id, Nickname = user.Nickname, Email = user.Email,
                Role = user.Role, Token = tokens.GenerateToken(user.Id, user.Email, user.Role) });
        });
        app.MapFallbackToFile("index.html");
    }
}
