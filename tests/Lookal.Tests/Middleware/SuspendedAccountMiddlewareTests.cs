using System.Security.Claims;
using Lookal.Tests.Helpers;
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
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639171111111",
            PhoneNumber = "+639171111111",
            FullName = "Active User",
            DateOfBirth = new DateOnly(1995, 1, 1),
            Status = AccountStatus.Active
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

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
    public async Task InvokeAsync_SuspendedUserOnBrowserGet_RedirectsToSuspendedPage()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639172222222",
            PhoneNumber = "+639172222222",
            FullName = "Suspended User",
            DateOfBirth = new DateOnly(1995, 1, 1),
            Status = AccountStatus.Suspended
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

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
    public async Task InvokeAsync_SuspendedUserOnPostRequest_Returns403WithE501AndShortCircuits()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639172222223",
            PhoneNumber = "+639172222223",
            FullName = "Suspended User",
            DateOfBirth = new DateOnly(1995, 1, 1),
            Status = AccountStatus.Suspended
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = BuildContext(user.Id, "/Requests/Create", HttpMethods.Post);

        // act
        await middleware.InvokeAsync(context, db);

        // assert
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        var body = await reader.ReadToEndAsync();

        Assert.That(nextCalled, Is.False);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(body, Is.EqualTo(TaskErrorMessages.E501));
    }

    [Test]
    public async Task InvokeAsync_SuspendedUserOnAjaxGet_Returns403WithE501()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639172222224",
            PhoneNumber = "+639172222224",
            FullName = "Suspended User",
            DateOfBirth = new DateOnly(1995, 1, 1),
            Status = AccountStatus.Suspended
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = BuildContext(user.Id, "/Requests", HttpMethods.Get);
        context.Request.Headers["X-Requested-With"] = "XMLHttpRequest";

        // act
        await middleware.InvokeAsync(context, db);

        // assert
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        var body = await reader.ReadToEndAsync();

        Assert.That(nextCalled, Is.False);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(body, Is.EqualTo(TaskErrorMessages.E501));
    }

    [Test]
    public async Task InvokeAsync_SuspendedUserOnJsonGet_Returns403WithE501()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639172222225",
            PhoneNumber = "+639172222225",
            FullName = "Suspended User",
            DateOfBirth = new DateOnly(1995, 1, 1),
            Status = AccountStatus.Suspended
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var nextCalled = false;
        var middleware = new SuspendedAccountMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var context = BuildContext(user.Id, "/Requests", HttpMethods.Get);
        context.Request.Headers.Accept = "application/json";

        // act
        await middleware.InvokeAsync(context, db);

        // assert
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);
        var body = await reader.ReadToEndAsync();

        Assert.That(nextCalled, Is.False);
        Assert.That(context.Response.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.That(body, Is.EqualTo(TaskErrorMessages.E501));
    }

    [TestCase("/Account/Suspended")]
    [TestCase("/account/suspended")]
    [TestCase("/Account/Logout")]
    [TestCase("/Account/Login")]
    public async Task InvokeAsync_SuspendedUserOnAuthBypassPaths_AllowsThrough(string path)
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639173333333",
            PhoneNumber = "+639173333333",
            FullName = "Suspended User",
            DateOfBirth = new DateOnly(1995, 1, 1),
            Status = AccountStatus.Suspended
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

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
