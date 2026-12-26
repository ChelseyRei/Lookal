using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Data;

public static class DbInitializer
{
    public const string AdminRoleName = "Admin";

    private const string DefaultAdminPhone = "+639170000000";
    private const string DefaultAdminFullName = "Lookal Administrator";

    private static readonly (string Name, double CenterLat, double CenterLng, double RadiusKm, string InviteCode)[] SampleCommunities =
    [
        ("Riverside Community", 14.5995, 120.9842, 2.5, "RIVER-01"),
        ("Kapitolyo Village", 14.5703, 121.0598, 2.0, "KAP-01"),
        ("Sta. Mesa Community", 14.5995, 121.0108, 2.0, "STAMESA2026")
    ];

    public static async Task SeedAsync(
        IServiceProvider services,
        IHostEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        using var scope = services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(DbInitializer));

        if (!await roleManager.RoleExistsAsync(AdminRoleName))
        {
            var roleResult = await roleManager.CreateAsync(new IdentityRole<Guid>(AdminRoleName));
            if (!roleResult.Succeeded)
            {
                logger.LogWarning(
                    "Failed to create role {Role}: {Errors}",
                    AdminRoleName,
                    string.Join(", ", roleResult.Errors.Select(e => e.Description)));
                return;
            }
        }

        if (!environment.IsDevelopment())
            return;

        await SeedDevelopmentAdminAsync(userManager, configuration, logger);
        await SeedDevelopmentCommunitiesAsync(db, cancellationToken);
    }

    private static async Task SeedDevelopmentAdminAsync(
        UserManager<ApplicationUser> userManager,
        IConfiguration configuration,
        ILogger logger)
    {
        // kinukuha ung admin password mula sa user secrets/config pra wla hardcoded password sa repo
        var adminPassword = configuration["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(adminPassword))
        {
            logger.LogWarning(
                "Skipping development admin seeding because 'Seed:AdminPassword' is not set. Run: dotnet user-secrets set \"Seed:AdminPassword\" \"<your-password>\" --project src/Lookal.Web");
            return;
        }

        var rawPhone = configuration["Seed:AdminPhone"];
        var adminPhone = AccountService.NormalizePhone(rawPhone) ?? DefaultAdminPhone;
        var adminFullName = string.IsNullOrWhiteSpace(configuration["Seed:AdminFullName"])
            ? DefaultAdminFullName
            : configuration["Seed:AdminFullName"]!.Trim();

        var admin = await userManager.FindByNameAsync(adminPhone);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = adminPhone,
                PhoneNumber = adminPhone,
                PhoneNumberConfirmed = true,
                FullName = adminFullName,
                DateOfBirth = new DateOnly(1995, 1, 1),
                VerificationStatus = VerificationStatus.Verified,
                Status = AccountStatus.Active,
                CreatedAt = DateTime.UtcNow
            };

            var createResult = await userManager.CreateAsync(admin, adminPassword);
            if (!createResult.Succeeded)
            {
                logger.LogWarning(
                    "Failed to seed development admin account {Phone}: {Errors}",
                    adminPhone,
                    string.Join(", ", createResult.Errors.Select(e => e.Description)));
                return;
            }
        }

        if (!await userManager.IsInRoleAsync(admin, AdminRoleName))
        {
            var addToRoleResult = await userManager.AddToRoleAsync(admin, AdminRoleName);
            if (!addToRoleResult.Succeeded)
            {
                logger.LogWarning(
                    "Failed to assign role {Role} to {Phone}: {Errors}",
                    AdminRoleName,
                    adminPhone,
                    string.Join(", ", addToRoleResult.Errors.Select(e => e.Description)));
            }
        }
    }

    private static async Task SeedDevelopmentCommunitiesAsync(
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        var existingCodes = await db.Set<Community>()
            .AsNoTracking()
            .Select(c => c.InviteCode)
            .ToListAsync(cancellationToken);

        var existingNames = await db.Set<Community>()
            .AsNoTracking()
            .Select(c => c.Name)
            .ToListAsync(cancellationToken);

        var codeSet = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);
        var nameSet = new HashSet<string>(existingNames, StringComparer.OrdinalIgnoreCase);
        var added = false;
        var utcNow = DateTime.UtcNow;

        foreach (var (name, centerLat, centerLng, radiusKm, inviteCode) in SampleCommunities)
        {
            if (codeSet.Contains(inviteCode) || nameSet.Contains(name))
                continue;

            db.Set<Community>().Add(new Community(
                name: name,
                centerLat: centerLat,
                centerLng: centerLng,
                radiusKm: radiusKm,
                inviteCode: inviteCode,
                createdAtUtc: utcNow));
            codeSet.Add(inviteCode);
            nameSet.Add(name);
            added = true;
        }

        if (added)
            await db.SaveChangesAsync(cancellationToken);
    }
}
