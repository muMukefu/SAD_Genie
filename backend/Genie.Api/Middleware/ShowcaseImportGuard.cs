using System.Threading.RateLimiting;
using Genie.Api.Extensions;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace Genie.Api.Middleware;

// Run after authorization, before MVC reads any IAM credentials.
internal sealed class ShowcaseImportGuard : IMiddleware, IDisposable
{
    private static FixedWindowRateLimiterOptions Window(int permits) => new()
    {
        PermitLimit = permits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
    };

    private readonly PartitionedRateLimiter<Guid> _accounts = PartitionedRateLimiter.Create<Guid, Guid>(
        id => RateLimitPartition.GetFixedWindowLimiter(id, _ => Window(6)));
    private readonly FixedWindowRateLimiter _total = new(Window(30));
    private readonly ConcurrencyLimiter _active = new(new() { PermitLimit = 4, QueueLimit = 0 });

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (!Classroom.IsUrpAction(context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>()))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        if (context.User.Identity?.IsAuthenticated != true)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        using var account = _accounts.AttemptAcquire(context.User.GetUserId());
        using var active = account.IsAcquired ? _active.AttemptAcquire() : null;
        using var total = active?.IsAcquired == true ? _total.AttemptAcquire() : null;
        if (total?.IsAcquired != true)
        {
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = "60";
            await context.Response.WriteAsJsonAsync(new { detail = "教务请求较多，请稍后再试。" });
            return;
        }
        await next(context);
    }

    public void Dispose()
    {
        _accounts.Dispose();
        _total.Dispose();
        _active.Dispose();
    }
}
