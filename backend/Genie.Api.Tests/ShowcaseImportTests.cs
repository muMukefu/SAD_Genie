using System.Security.Claims;
using Genie.Api.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Xunit;

namespace Genie.Api.Tests;

public class ShowcaseImportTests
{
    private static DefaultHttpContext Request(string action, Guid? account = null)
    {
        var context = new DefaultHttpContext();
        var descriptor = new ControllerActionDescriptor { ControllerName = "Courses", ActionName = action };
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(descriptor), action));
        if (account.HasValue)
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", account.Value.ToString())], "test"));
        return context;
    }

    [Theory]
    [InlineData("FetchTerms")]
    [InlineData("FetchFromUrp")]
    public async Task OnlySignedInShowcaseRequestsPass(string action)
    {
        using var guard = new ShowcaseImportGuard();
        var anonymous = Request(action);
        var descriptor = anonymous.GetEndpoint()!.Metadata.GetMetadata<ControllerActionDescriptor>();
        Assert.True(Classroom.IsBlocked(descriptor, false, "POST"));
        Assert.False(Classroom.IsBlocked(descriptor, true, "POST"));
        await guard.InvokeAsync(anonymous, _ => throw new Exception("Anonymous request passed"));
        Assert.Equal(401, anonymous.Response.StatusCode);
        var signedIn = Request(action, Guid.NewGuid());
        await guard.InvokeAsync(signedIn, ctx => { ctx.Response.StatusCode = 204; return Task.CompletedTask; });
        Assert.Equal(204, signedIn.Response.StatusCode);
        Assert.Equal("no-store", signedIn.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task ImportLimitsAreSharedAcrossBothActionsAndIsolatedByAccount()
    {
        using var guard = new ShowcaseImportGuard();
        for (var i = 0; i < 5; i++)
        {
            var user = Guid.NewGuid();
            for (var n = 0; n < 6; n++)
            {
                var request = Request(n % 2 == 0 ? "FetchTerms" : "FetchFromUrp", user);
                await guard.InvokeAsync(request, _ => Task.CompletedTask);
                Assert.Equal(200, request.Response.StatusCode);
            }
            var limited = Request("FetchTerms", user);
            await guard.InvokeAsync(limited, _ => throw new Exception("Account limit missed"));
            Assert.Equal(429, limited.Response.StatusCode);
        }
        var extra = Request("FetchFromUrp", Guid.NewGuid());
        await guard.InvokeAsync(extra, _ => throw new Exception("Global limit missed"));
        Assert.Equal(429, extra.Response.StatusCode);
    }

    [Theory]
    [InlineData("Admin", "List")]
    [InlineData("Management", "List")]
    [InlineData("Auth", "ChangePassword")]
    [InlineData("AiPreferences", "Update")]
    [InlineData("Genie", "Trigger")]
    public void PrivilegedActionsStayBlocked(string controller, string action)
    {
        var descriptor = new ControllerActionDescriptor { ControllerName = controller, ActionName = action };
        Assert.True(Classroom.IsBlocked(descriptor, true, "POST"));
    }
}
