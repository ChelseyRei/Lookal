using System.Security.Claims;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Middleware;

// srp - hiwalay na middleware na e-501 suspended account enforcement lng ung trabaho
public sealed class SuspendedAccountMiddleware
{
    private static readonly PathString[] BypassPaths =
    [
        new("/Account/Suspended"),
        new("/Account/Logout"),
        new("/Account/Login")
    ];

    private readonly RequestDelegate _next;

    public SuspendedAccountMiddleware(RequestDelegate next)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
    }

    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        // bypass auth/suspended routes para di mag-redirect loop and users can still log out
        if (IsBypassPath(context.Request.Path))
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
                    // browser get redirects to suspended page lang, keep 403 for post/ajax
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

    private static bool IsBypassPath(PathString path)
    {
        foreach (var bypass in BypassPaths)
        {
            if (path.StartsWithSegments(bypass, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool IsBrowserPageGet(HttpRequest request)
    {
        if (!HttpMethods.IsGet(request.Method) ||
            string.Equals(request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var accept = request.Headers.Accept.ToString();
        return !accept.Contains("application/json", StringComparison.OrdinalIgnoreCase) ||
               accept.Contains("text/html", StringComparison.OrdinalIgnoreCase);
    }
}
