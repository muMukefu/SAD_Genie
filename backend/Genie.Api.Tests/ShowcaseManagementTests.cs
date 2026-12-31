using System.Security.Claims;
using Genie.Api.Common;
using Genie.Api.Controllers;
using Genie.Api.Enums;
using Genie.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Xunit;

namespace Genie.Api.Tests;

public class ShowcaseManagementTests
{
    [Theory]
    [InlineData("Overview", "GET")]
    [InlineData("Users", "GET")]
    [InlineData("Reports", "GET")]
    [InlineData("ContentList", "GET")]
    [InlineData("Actions", "GET")]
    [InlineData("Report", "POST")]
    [InlineData("Decide", "POST")]
    [InlineData("Remove", "POST")]
    [InlineData("ChangeUser", "POST")]
    public void ReviewedRoutesOnlyAvailableInShowcase(string name, string method)
    {
        var action = new ControllerActionDescriptor { ControllerName = "Management", ActionName = name };
        Assert.False(Classroom.IsBlocked(action, true, method));
        Assert.True(Classroom.IsBlocked(action, false, method));
    }

    [Fact]
    public async Task AllSectionsCheckCurrentRoleEvenWithAnExistingSession()
    {
        await using var db = TestDb.Create();
        var user = await TestDb.CreateUserAsync(db, "moderator@example.test");
        var controller = new ManagementController(db, new ModerationService(db))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", user.Id.ToString())], "test"))
                }
            }
        };
        Func<Task<IActionResult>>[] sections = [
            () => controller.Overview(default), () => controller.Users(null, default),
            () => controller.Reports(default), () => controller.ContentList(null, default),
            () => controller.ContentList(null, default, comments: true), () => controller.Actions(null, default)
        ];
        user.Role = UserRole.Admin;
        await db.SaveChangesAsync();
        foreach (var section in sections) Assert.IsType<OkObjectResult>(await section());
        user.Role = UserRole.Student;
        await db.SaveChangesAsync();
        foreach (var section in sections)
            Assert.Equal(403, (await Assert.ThrowsAsync<DomainException>(section)).Status);
    }
}
