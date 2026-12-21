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
    private static DefaultHttpContext BuildContext(Guid userId, string path)
    {
        var context = new DefaultHttpContext
        {
            Response = { Body = new MemoryStream() }
        };
        context.Request.Path = path;
        context.User = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, userId.ToString())],
                authenticationType: "TestAuth"));
        return context;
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
    public async Task InvokeAsync_SuspendedUserOnProtectedPath_Returns403WithE501AndShortCircuits()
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

        var context = BuildContext(user.Id, "/Requests");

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
