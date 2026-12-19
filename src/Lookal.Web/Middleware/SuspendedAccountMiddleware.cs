using System.Security.Claims;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Middleware;

// standalone middleware pra ma-enforce ung e-501 (suspended account) globally
// di na kailangan galawin ung accountcontroller.cs ng teammates
public sealed class SuspendedAccountMiddleware
{
    private readonly RequestDelegate _next;

    public SuspendedAccountMiddleware(RequestDelegate next)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
    }

    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        // hayaan makalusot ung login/logout paths pra makapag-sign out pa din ung suspended user
        var path = context.Request.Path.Value ?? string.Empty;
        if (path.StartsWith("/Account/Logout", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/Account/Login", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        if (context.User.Identity?.IsAuthenticated == true)
        {
            var idClaim = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (Guid.TryParse(idClaim, out var userId))
            {
                // asnotracking pra mabilis ung per-request suspension check
                var isSuspended = await db.Users
                    .AsNoTracking()
                    .AnyAsync(u => u.Id == userId && u.Status == AccountStatus.Suspended, context.RequestAborted);

                if (isSuspended)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    await context.Response.WriteAsync(TaskErrorMessages.E501, context.RequestAborted);
                    return;
                }
            }
        }

        await _next(context);
    }
}
