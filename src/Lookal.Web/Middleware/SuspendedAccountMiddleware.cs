using System.Security.Claims;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Middleware;

// srp - hiwalay na middleware na e-501 suspended account enforcement lng ung trabaho
public sealed class SuspendedAccountMiddleware
{
    private readonly RequestDelegate _next;

    public SuspendedAccountMiddleware(RequestDelegate next)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
    }

    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        // hayaan makalusot ung login, logout, at suspended page pra wlang redirect loop at makapag-sign out pa din
        var path = context.Request.Path;
        if (path.StartsWithSegments("/Account/Suspended", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/Account/Logout", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWithSegments("/Account/Login", StringComparison.OrdinalIgnoreCase))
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
                    // browser page get -> 302 sa suspended page; post o ajax/json -> 403 e-501 lng
                    if (IsBrowserPageGet(context.Request))
                    {
                        context.Response.Redirect("/Account/Suspended");
                        return;
                    }

                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    context.Response.ContentType = "text/plain; charset=utf-8";
                    await context.Response.WriteAsync(TaskErrorMessages.E501, context.RequestAborted);
                    return;
                }
            }
        }

        await _next(context);
    }

    private static bool IsBrowserPageGet(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method))
            return false;

        if (string.Equals(request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
            return false;

        var accept = request.Headers.Accept.ToString();
        var wantsJson = accept.Contains("application/json", StringComparison.OrdinalIgnoreCase);
        var acceptsHtml = accept.Contains("text/html", StringComparison.OrdinalIgnoreCase);

        return !(wantsJson && !acceptsHtml);
    }
}
