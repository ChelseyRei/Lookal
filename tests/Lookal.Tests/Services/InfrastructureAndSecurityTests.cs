using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Moderation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Lookal.Tests.Services;

[TestFixture]
public class InfrastructureAndSecurityTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);

    private static ServiceProvider CreateSeedServiceProvider(IDictionary<string, string?>? configValues = null)
    {
        var dbName = $"lookal_seed_test_{Guid.NewGuid():N}";
        var configBuilder = new ConfigurationBuilder();
        if (configValues is not null)
            configBuilder.AddInMemoryCollection(configValues);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configBuilder.Build());
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(dbName));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();
        return services.BuildServiceProvider();
    }

    [Test]
    public async Task LocalPrivateFileStorageService_RoundTripsDeletesValidFileAndBlocksPathTraversal()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"lookal_storage_test_{Guid.NewGuid():N}");
        var siblingDir = tempRoot + Path.DirectorySeparatorChar + "App_Data" + Path.DirectorySeparatorChar + "private-uploads2";
        Directory.CreateDirectory(tempRoot);
        Directory.CreateDirectory(siblingDir);

        try
        {
            // arrange
            var outsideFile = Path.Combine(tempRoot, "outside.txt");
            await File.WriteAllTextAsync(outsideFile, "secret-outside");

            var siblingFile = Path.Combine(siblingDir, "escape.jpg");
            await File.WriteAllBytesAsync(siblingFile, [1, 2, 3]);

            var storage = new LocalPrivateFileStorageService(new TestWebHostEnvironment { ContentRootPath = tempRoot });
            byte[] payload = [0xFF, 0xD8, 0xFF, 0xE0, 0x10];

            // act
            var relativePath = await storage.SavePrivateFileAsync("verifications", ".jpg", payload);
            var readBack = await storage.ReadPrivateFileAsync(relativePath);

            // assert
            Assert.That(relativePath, Does.StartWith(Path.Combine("App_Data", "private-uploads", "verifications")));
            Assert.That(readBack, Is.EqualTo(payload));
            Assert.That(await storage.ReadPrivateFileAsync("App_Data/private-uploads/../../outside.txt"), Is.Null);
            Assert.That(await storage.ReadPrivateFileAsync(outsideFile), Is.Null);
            Assert.That(await storage.ReadPrivateFileAsync("App_Data/private-uploads2/escape.jpg"), Is.Null);
            Assert.That(await storage.ReadPrivateFileAsync("App_Data/private-uploads/verifications/does-not-exist.jpg"), Is.Null);
            Assert.ThrowsAsync<ArgumentException>(() => storage.SavePrivateFileAsync("..", ".jpg", payload));
            Assert.ThrowsAsync<ArgumentException>(() => storage.SavePrivateFileAsync("   ", ".jpg", payload));

            // delete valid file + verify traversal delete cannot touch outside.txt
            await storage.DeletePrivateFileAsync("App_Data/private-uploads/../../outside.txt");
            Assert.That(File.Exists(outsideFile), Is.True);

            await storage.DeletePrivateFileAsync(relativePath);
            Assert.That(await storage.ReadPrivateFileAsync(relativePath), Is.Null);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Test]
    public async Task DbInitializer_InDevelopment_WithConfiguredPassword_SeedsAdminAndCommunitiesIdempotently()
    {
        // arrange
        await using var provider = CreateSeedServiceProvider(new Dictionary<string, string?>
        {
            ["Seed:AdminPassword"] = "TestSeedAdmin123!"
        });
        var env = new TestWebHostEnvironment { EnvironmentName = "Development" };

        // act
        await DbInitializer.SeedAsync(provider, env);
        await DbInitializer.SeedAsync(provider, env);

        // assert
        using var scope = provider.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.That(await roleManager.Roles.CountAsync(), Is.EqualTo(1));
        Assert.That(await roleManager.RoleExistsAsync(DbInitializer.AdminRoleName), Is.True);

        var users = await userManager.Users.ToListAsync();
        Assert.That(users, Has.Count.EqualTo(1));
        Assert.That(users[0].PhoneNumber, Is.EqualTo("+639170000000"));
        Assert.That(await userManager.IsInRoleAsync(users[0], DbInitializer.AdminRoleName), Is.True);

        var communities = await db.Set<Community>().OrderBy(c => c.InviteCode).ToListAsync();
        Assert.That(communities.Select(c => c.InviteCode), Is.EqualTo(new[] { "KAP-01", "RIVER-01", "STAMESA2026" }));
    }

    [Test]
    public async Task DbInitializer_InDevelopment_WithoutConfiguredPassword_SkipsAdminButSeedsRoleAndCommunities()
    {
        // arrange - wla seed:adminpassword sa config pra siguradong skip ung admin seeding
        await using var provider = CreateSeedServiceProvider();
        var env = new TestWebHostEnvironment { EnvironmentName = "Development" };

        // act
        await DbInitializer.SeedAsync(provider, env);

        // assert
        using var scope = provider.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.That(await roleManager.RoleExistsAsync(DbInitializer.AdminRoleName), Is.True);
        Assert.That(await db.Users.CountAsync(), Is.EqualTo(0));
        Assert.That(await db.Set<Community>().CountAsync(), Is.EqualTo(3));
    }

    [Test]
    public async Task DbInitializer_InProduction_CreatesAdminRoleOnly()
    {
        // arrange
        await using var provider = CreateSeedServiceProvider();
        var env = new TestWebHostEnvironment { EnvironmentName = "Production" };

        // act
        await DbInitializer.SeedAsync(provider, env);

        // assert
        using var scope = provider.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.That(await roleManager.RoleExistsAsync(DbInitializer.AdminRoleName), Is.True);
        Assert.That(await db.Users.CountAsync(), Is.EqualTo(0));
        Assert.That(await db.Set<Community>().CountAsync(), Is.EqualTo(0));
    }

    [Test]
    public async Task AdminService_GetVerificationSubmissionByIdAndReporterNotification_WorkAsExpected()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var adminRole = new IdentityRole<Guid>(DbInitializer.AdminRoleName)
        {
            Id = Guid.NewGuid(),
            NormalizedName = DbInitializer.AdminRoleName.ToUpperInvariant()
        };
        var admin = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639170000001", PhoneNumber = "+639170000001", FullName = "Admin", DateOfBirth = new DateOnly(1990, 1, 1) };
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171111111", PhoneNumber = "+639171111111", FullName = "Helper", DateOfBirth = new DateOnly(1995, 1, 1), VerificationStatus = VerificationStatus.Pending };
        var submission = new VerificationSubmission(user.Id, "App_Data/private-uploads/verifications/id.jpg", "App_Data/private-uploads/verifications/selfie.png", BaseUtc);
        var reporterId = Guid.NewGuid();
        var report = new Report(reporterId, ReportTargetType.User, user.Id, "Spam", createdAtUtc: BaseUtc);

        db.Roles.Add(adminRole);
        db.Users.AddRange(admin, user);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = admin.Id, RoleId = adminRole.Id });
        db.Set<VerificationSubmission>().Add(submission);
        db.Set<Report>().Add(report);
        await db.SaveChangesAsync();

        var service = new AdminService(
            db,
            [new DismissModerationHandler(), new WarnModerationHandler(db), new SuspendModerationHandler(db), new RemoveModerationHandler(db)],
            new FixedTimeProvider(BaseUtc));

        // act
        var found = await service.GetVerificationSubmissionByIdAsync(submission.Id);
        var missing = await service.GetVerificationSubmissionByIdAsync(Guid.NewGuid());
        var modResult = await service.ModerateReportAsync(report.Id, admin.Id, ReportStatus.Dismissed);

        // assert
        Assert.That(found, Is.Not.Null);
        Assert.That(found!.Id, Is.EqualTo(submission.Id));
        Assert.That(missing, Is.Null);
        Assert.That(modResult.Succeeded, Is.True);

        var reporterNotifs = db.Set<Notification>()
            .Where(n => n.UserId == reporterId && n.Type == NotificationType.ReportResolved)
            .ToList();
        Assert.That(reporterNotifs, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task CommunityService_AdminQueriesIncludeInactiveCommunities()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));

        var active = await service.CreateCommunityAsync(new CreateCommunityDto("Active Area", 14.60, 121.05, 2.0, "ACT-01"));
        var inactive = await service.CreateCommunityAsync(new CreateCommunityDto("Inactive Area", 14.61, 121.06, 2.0, "INA-01"));
        await service.DeactivateCommunityAsync(inactive.Value!.Id);

        // act
        var allForAdmin = await service.GetAllCommunitiesForAdminAsync();
        var fetchedById = await service.GetByIdAsync(inactive.Value.Id);

        // assert
        Assert.That(allForAdmin.Select(c => c.Id), Is.EquivalentTo(new[] { active.Value!.Id, inactive.Value.Id }));
        Assert.That(fetchedById, Is.Not.Null);
        Assert.That(fetchedById!.IsActive, Is.False);
    }

    [Test]
    public async Task TransactionAndRatingServices_EmitPaymentAndCompletionNotificationsWithoutDuplicates()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requesterId = Guid.NewGuid();
        var helperId = Guid.NewGuid();
        var request = new ErrandRequest(requesterId, comm.Id, "Medicine run", "Buy vitamins", RequestCategory.Medicine, 14.60, 120.99, BaseUtc.AddHours(3), 60m, createdAtUtc: BaseUtc);
        request.AcceptByHelper(helperId, BaseUtc.AddMinutes(5));
        request.ConfirmHelper(requesterId, BaseUtc.AddMinutes(6));
        request.StartTask(helperId);
        request.MarkDelivered(helperId, BaseUtc.AddMinutes(20));
        request.ConfirmDelivery(requesterId);

        db.Set<Community>().Add(comm);
        db.Set<ErrandRequest>().Add(request);
        await db.SaveChangesAsync();

        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(25));
        var txService = new TransactionService(db, clock);
        var ratingService = new RatingService(db, clock);

        // act - paulit-ulit na confirm ng iisang user dapat di dumoble ung notification
        await txService.ConfirmCashPaymentAsync(request.Id, requesterId);
        await txService.ConfirmCashPaymentAsync(request.Id, requesterId);
        var paymentNotifsAfterFirst = db.Set<Notification>().Where(n => n.Type == NotificationType.PaymentConfirmed).ToList();

        clock.Advance(TimeSpan.FromMinutes(2));
        await txService.ConfirmCashPaymentAsync(request.Id, helperId);
        var paymentNotifsAfterBoth = db.Set<Notification>().Where(n => n.Type == NotificationType.PaymentConfirmed).ToList();

        await ratingService.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, 5, "Fast"));
        await ratingService.SubmitRatingAsync(helperId, new SubmitRatingDto(request.Id, 5, "Kind"));
        var completedNotifs = db.Set<Notification>().Where(n => n.Type == NotificationType.TaskCompleted).ToList();

        // assert
        Assert.That(paymentNotifsAfterFirst, Has.Count.EqualTo(1));
        Assert.That(paymentNotifsAfterFirst[0].UserId, Is.EqualTo(helperId));
        Assert.That(paymentNotifsAfterBoth, Has.Count.EqualTo(3));
        Assert.That(completedNotifs.Select(n => n.UserId), Is.EquivalentTo(new[] { requesterId, helperId }));
    }

    [Test]
    public void TimeFormatHelper_ConvertsUtcToManilaTimeCorrectly()
    {
        // arrange - 2026-12-20 16:30 UTC -> 2026-12-21 00:30 PHT (+8)
        var utc = new DateTime(2026, 12, 20, 16, 30, 0, DateTimeKind.Utc);

        // act
        var manila = TimeFormatHelper.ToManilaTime(utc);
        var formattedDateTime = TimeFormatHelper.FormatManilaDateTime(utc);
        var formattedDate = TimeFormatHelper.FormatManilaDate(utc);

        // assert
        Assert.That(manila.Year, Is.EqualTo(2026));
        Assert.That(manila.Month, Is.EqualTo(12));
        Assert.That(manila.Day, Is.EqualTo(21));
        Assert.That(manila.Hour, Is.EqualTo(0));
        Assert.That(manila.Minute, Is.EqualTo(30));
        Assert.That(formattedDateTime, Does.EndWith("PHT"));
        Assert.That(formattedDate, Is.EqualTo("Dec 21, 2026"));
    }

    [Test]
    public async Task AddLookalTaskEngine_ResolvesAllRegisteredServicesCleanly()
    {
        // arrange
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IWebHostEnvironment>(new TestWebHostEnvironment());
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase($"di_smoke_{Guid.NewGuid():N}"));
        services.AddLookalTaskEngine();

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;

        // act & assert
        Assert.That(sp.GetRequiredService<IRequestService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<ICommunityService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<IChatService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<ITransactionService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<IRatingService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<ISafetyService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<INotificationService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<IVerificationService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<IAdminService>(), Is.Not.Null);
        Assert.That(sp.GetRequiredService<ITaskLifecycleProcessor>(), Is.Not.Null);
    }
}
