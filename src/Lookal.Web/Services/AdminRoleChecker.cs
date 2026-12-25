using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// shared helper pra sa service-level admin role check at admin notification recipients
internal static class AdminRoleChecker
{
    public static async Task<bool> IsAdminAsync(
        AppDbContext db,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
            return false;

        var adminRoleNormalized = DbInitializer.AdminRoleName.ToUpperInvariant();

        return await (
            from ur in db.UserRoles.AsNoTracking()
            join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == userId &&
                  (r.NormalizedName == adminRoleNormalized || r.Name == DbInitializer.AdminRoleName)
            select ur.UserId
        ).AnyAsync(cancellationToken);
    }

    public static async Task<IReadOnlyList<Guid>> GetActiveAdminUserIdsAsync(
        AppDbContext db,
        CancellationToken cancellationToken = default)
    {
        var adminRoleNormalized = DbInitializer.AdminRoleName.ToUpperInvariant();

        return await (
            from ur in db.UserRoles.AsNoTracking()
            join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
            join u in db.Users.AsNoTracking() on ur.UserId equals u.Id
            where (r.NormalizedName == adminRoleNormalized || r.Name == DbInitializer.AdminRoleName) &&
                  u.Status == AccountStatus.Active
            select u.Id
        ).Distinct().ToListAsync(cancellationToken);
    }
}
