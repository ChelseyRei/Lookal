using System.Security.Claims;
using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Middleware;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Http;
using NUnit.Framework;

namespace Lookal.Tests.Middleware;

[TestFixture]
public class SuspendedAccountMiddlewareTests
{
    private static DefaultHttpContext BuildContext(Guid? userId, string path, string method = "GET")
    {
        var context = new DefaultHttpContext
        {
            Response = { Body = new MemoryStream() }
        };
        context.Request.Method = method;
        context.Request.Path = path;

        if (userId.HasValue)
        {
            context.User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString())],
                    authenticationType: "TestAuth"));
        }

        return context;
    }

    private static async Task<ApplicationUser> SeedUserAsync(AppDbContext db, string phone, AccountStatus status)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = phone,
            PhoneNumber = phone,
            FullName = status == AccountStatus.Suspended ? "Suspended User" : "Active User",
            DateOfBirth = new DateOnly(1995, 1, 1),
            Status = status
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    private static async Task<string> ReadResponseBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        return await reader.ReadToEndAsync();
    }

    [Test]
    public async Task InvokeAsync_UnauthenticatedUser_PassesThroughToNextMiddleware()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = BuildContext(null, "/Requests");

        // act
        await middleware.InvokeAsync(context, db);

        // assert
        Assert.That(nextCalled, Is.True);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }

    [Test]
    public async Task InvokeAsync_ActiveUser_PassesThroughToNextMiddleware()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = await SeedUserAsync(db, "+639171111111", AccountStatus.Active);

        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = BuildContext(user.Id, "/Requests");

        // act
        await middleware.InvokeAsync(context, db);

        // assert
        Assert.That(nextCalled, Is.True);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status200OK));
    }

    [Test]
    public async Task InvokeAsync_SuspendedUserOnBrowserHtmlGet_RedirectsToSuspendedPage()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = await SeedUserAsync(db, "+639172222221", AccountStatus.Suspended);
        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ => { nextCalled = true; return Task.CompletedTask; });
        var context = BuildContext(user.Id, "/Requests", HttpMethods.Get);
        context.Request.Headers.Accept = "text/html,application/xhtml+xml";

        // act
        await middleware.InvokeAsync(context, db);

        // assert
        Assert.That(nextCalled, Is.False);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status302Found));
        Assert.That(context.Response.Headers.Location.ToString(), Is.EqualTo("/Account/Suspended"));
    }

    [Test]
    public async Task InvokeAsync_SuspendedUserOnNonHtmlPostAjaxOrCliGet_Returns403WithE501()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = await SeedUserAsync(db, "+639172222222", AccountStatus.Suspended);
        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ => { nextCalled = true; return Task.CompletedTask; });

        var cliGetContext = BuildContext(user.Id, "/Requests", HttpMethods.Get);
        var imageGetContext = BuildContext(user.Id, "/Admin/VerificationFile", HttpMethods.Get);
        imageGetContext.Request.Headers.Accept = "image/webp,image/*,*/*;q=0.8";
        var ajaxGetContext = BuildContext(user.Id, "/Requests", HttpMethods.Get);
        ajaxGetContext.Request.Headers.Accept = "text/html";
        ajaxGetContext.Request.Headers["X-Requested-With"] = "XMLHttpRequest";
        var postContext = BuildContext(user.Id, "/Requests/Create", HttpMethods.Post);
        postContext.Request.Headers.Accept = "text/html";

        // act
        await middleware.InvokeAsync(cliGetContext, db);
        await middleware.InvokeAsync(imageGetContext, db);
        await middleware.InvokeAsync(ajaxGetContext, db);
        await middleware.InvokeAsync(postContext, db);

        // assert
        Assert.That(nextCalled, Is.False);
        foreach (var ctx in new[] { cliGetContext, imageGetContext, ajaxGetContext, postContext })
        {
            Assert.That(ctx.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
            Assert.That(await ReadResponseBodyAsync(ctx), Is.EqualTo(TaskErrorMessages.E501));
        }
    }

    [TestCase("/Account/Suspended")]
    [TestCase("/account/suspended")]
    [TestCase("/Account/Logout")]
    [TestCase("/Account/Login")]
    public async Task InvokeAsync_SuspendedUserOnAuthBypassPaths_AllowsThrough(string path)
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = await SeedUserAsync(db, "+639173333333", AccountStatus.Suspended);

        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = BuildContext(user.Id, path);

        // act
        await middleware.InvokeAsync(context, db);

        // assert
        Assert.That(nextCalled, Is.True);
    }
}
