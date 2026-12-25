using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Identity;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa communityservice (invite code, unique checks, active status, at admin deactivate)
[TestFixture]
public class CommunityServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task CreateCommunityAsync_WhenValid_CreatesActiveCommunityWithUppercaseCode()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var dto = new CreateCommunityDto("Riverside Village", 14.5995, 120.9842, 2.5, "river-2026");

        // act
        var result = await service.CreateCommunityAsync(dto);

        // assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Value, Is.Not.Null);
        Assert.That(result.Value!.InviteCode, Is.EqualTo("RIVER-2026"));
        Assert.That(result.Value.IsActive, Is.True);
    }

    [Test]
    public async Task CreateCommunityAsync_WhenDuplicateNameOrInviteCode_ReturnsFailure()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        await service.CreateCommunityAsync(new CreateCommunityDto("Kapitolyo", 14.57, 121.06, 3.0, "KAP-01"));

        // act - pareho ung name (case-insensitive) at isa pang pareho ung invite code
        var dupName = await service.CreateCommunityAsync(new CreateCommunityDto("kapitolyo", 14.57, 121.06, 3.0, "KAP-02"));
        var dupCode = await service.CreateCommunityAsync(new CreateCommunityDto("San Antonio", 14.57, 121.06, 3.0, "kap-01"));

        // assert
        Assert.That(dupName.Succeeded, Is.False);
        Assert.That(dupName.Errors[0].Code, Is.EqualTo("DUPLICATE_NAME"));
        Assert.That(dupCode.Succeeded, Is.False);
        Assert.That(dupCode.Errors[0].Code, Is.EqualTo("DUPLICATE_CODE"));
    }

    [Test]
    public async Task CreateCommunityAsync_WhenRadiusIsZeroOrNegative_ReturnsFailure()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));

        // act
        var result = await service.CreateCommunityAsync(new CreateCommunityDto("Test Area", 14.5, 121.0, 0, "TST-01"));

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("RADIUS"));
    }

    [Test]
    public async Task JoinCommunityAsync_WhenCommunityIsActive_AssignsUserCommunityId()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var created = await service.CreateCommunityAsync(new CreateCommunityDto("Greenhills", 14.60, 121.05, 2.0, "GH-100"));

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639171234567",
            PhoneNumber = "+639171234567",
            FullName = "Ana Reyes",
            DateOfBirth = new DateOnly(1998, 5, 10)
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act - case-insensitive invite code lookup
        var joinResult = await service.JoinCommunityAsync(user.Id, "gh-100");

        // assert
        Assert.That(joinResult.Succeeded, Is.True);
        Assert.That(user.CommunityId, Is.EqualTo(created.Value!.Id));
    }

    [Test]
    public async Task JoinCommunityAsync_WhenCommunityIsDeactivated_RejectsJoin()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var created = await service.CreateCommunityAsync(new CreateCommunityDto("Old Village", 14.60, 121.05, 2.0, "OLD-01"));
        await service.DeactivateCommunityAsync(created.Value!.Id);

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639179999999",
            PhoneNumber = "+639179999999",
            FullName = "Mark Cruz",
            DateOfBirth = new DateOnly(1995, 1, 1)
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var joinResult = await service.JoinCommunityAsync(user.Id, "OLD-01");

        // assert
        Assert.That(joinResult.Succeeded, Is.False);
        Assert.That(joinResult.Errors[0].Code, Is.EqualTo("INACTIVE"));
    }

    [Test]
    public async Task GetActiveCommunitiesAsync_ExcludesDeactivatedCommunities()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var active = await service.CreateCommunityAsync(new CreateCommunityDto("Active Village", 14.60, 121.05, 2.0, "ACT-01"));
        var inactive = await service.CreateCommunityAsync(new CreateCommunityDto("Closed Village", 14.61, 121.06, 2.0, "CLS-01"));
        await service.DeactivateCommunityAsync(inactive.Value!.Id);

        // act
        var list = await service.GetActiveCommunitiesAsync();

        // assert
        Assert.That(list, Has.Count.EqualTo(1));
        Assert.That(list[0].Id, Is.EqualTo(active.Value!.Id));
    }

    [Test]
    public async Task JoinCommunityByIdAsync_WhenValidFirstJoin_AssignsUserCommunityId()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var created = await service.CreateCommunityAsync(new CreateCommunityDto("Riverside Village", 14.60, 121.05, 2.0, "RIV-01"));

        var user = CreateUser("+639171000001", "Juan Dela Cruz");
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var result = await service.JoinCommunityByIdAsync(user.Id, created.Value!.Id);

        // assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Value, Is.Not.Null);
        Assert.That(result.Value!.Id, Is.EqualTo(created.Value.Id));
        Assert.That(result.Value.Name, Is.EqualTo("Riverside Village"));
        Assert.That(user.CommunityId, Is.EqualTo(created.Value.Id));
    }

    [Test]
    public async Task JoinCommunityByIdAsync_WhenSwitchingCommunities_UpdatesUserCommunityId()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var communityA = await service.CreateCommunityAsync(new CreateCommunityDto("Community A", 14.60, 121.05, 2.0, "COM-A"));
        var communityB = await service.CreateCommunityAsync(new CreateCommunityDto("Community B", 14.61, 121.06, 2.5, "COM-B"));

        var user = CreateUser("+639171000002", "Maria Santos");
        user.CommunityId = communityA.Value!.Id;
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var result = await service.JoinCommunityByIdAsync(user.Id, communityB.Value!.Id);

        // assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Value!.Id, Is.EqualTo(communityB.Value.Id));
        Assert.That(user.CommunityId, Is.EqualTo(communityB.Value.Id));
    }

    [Test]
    public async Task JoinCommunityByIdAsync_WhenUserMissing_ReturnsFailure()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var created = await service.CreateCommunityAsync(new CreateCommunityDto("Kapitolyo", 14.57, 121.06, 2.0, "KAP-10"));

        // act
        var result = await service.JoinCommunityByIdAsync(Guid.NewGuid(), created.Value!.Id);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("AUTH"));
    }

    [Test]
    public async Task JoinCommunityByIdAsync_WhenUserSuspended_ReturnsE501Failure()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var created = await service.CreateCommunityAsync(new CreateCommunityDto("Kapitolyo", 14.57, 121.06, 2.0, "KAP-11"));

        var user = CreateUser("+639171000003", "Suspended User");
        user.Status = AccountStatus.Suspended;
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var result = await service.JoinCommunityByIdAsync(user.Id, created.Value!.Id);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("E-501"));
        Assert.That(result.Errors[0].Message, Is.EqualTo(TaskErrorMessages.E501));
        Assert.That(user.CommunityId, Is.Null);
    }

    [Test]
    public async Task JoinCommunityByIdAsync_WhenUserIsAdmin_RejectsJoin()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var created = await service.CreateCommunityAsync(new CreateCommunityDto("Admin Area", 14.58, 121.05, 2.0, "ADM-01"));

        var adminRole = new IdentityRole<Guid>(DbInitializer.AdminRoleName)
        {
            Id = Guid.NewGuid(),
            NormalizedName = DbInitializer.AdminRoleName.ToUpperInvariant()
        };
        var adminUser = CreateUser("+639171000004", "Lookal Admin");
        db.Roles.Add(adminRole);
        db.Users.Add(adminUser);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = adminUser.Id, RoleId = adminRole.Id });
        await db.SaveChangesAsync();

        // act
        var result = await service.JoinCommunityByIdAsync(adminUser.Id, created.Value!.Id);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
        Assert.That(adminUser.CommunityId, Is.Null);
    }

    [Test]
    public async Task JoinCommunityByIdAsync_WhenCommunityMissing_ReturnsFailure()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));

        var user = CreateUser("+639171000005", "Carlo Mendoza");
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var result = await service.JoinCommunityByIdAsync(user.Id, Guid.NewGuid());

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("NOT_FOUND"));
        Assert.That(user.CommunityId, Is.Null);
    }

    [Test]
    public async Task JoinCommunityByIdAsync_WhenCommunityIsInactive_RejectsJoin()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var created = await service.CreateCommunityAsync(new CreateCommunityDto("Closed Area", 14.59, 121.05, 2.0, "CLS-10"));
        await service.DeactivateCommunityAsync(created.Value!.Id);

        var user = CreateUser("+639171000006", "Liza Ramos");
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var result = await service.JoinCommunityByIdAsync(user.Id, created.Value.Id);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("INACTIVE"));
        Assert.That(user.CommunityId, Is.Null);
    }

    [Test]
    public async Task GetUserCurrentCommunityAsync_WhenUserHasCommunity_ReturnsCommunitySummary()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var created = await service.CreateCommunityAsync(new CreateCommunityDto("Sta Mesa", 14.60, 121.01, 2.5, "STM-01"));

        var user = CreateUser("+639171000007", "Bea Villanueva");
        user.CommunityId = created.Value!.Id;
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var current = await service.GetUserCurrentCommunityAsync(user.Id);

        // assert
        Assert.That(current, Is.Not.Null);
        Assert.That(current!.Id, Is.EqualTo(created.Value.Id));
        Assert.That(current.Name, Is.EqualTo("Sta Mesa"));
    }

    [Test]
    public async Task GetUserCurrentCommunityAsync_WhenUserHasNoCommunity_ReturnsNull()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));

        var user = CreateUser("+639171000008", "Paolo Lim");
        db.Users.Add(user);
        await db.SaveChangesAsync();

        // act
        var current = await service.GetUserCurrentCommunityAsync(user.Id);

        // assert
        Assert.That(current, Is.Null);
    }

    [Test]
    public async Task GetUserCurrentCommunityAsync_WhenUserMissing_ReturnsNull()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));

        // act
        var current = await service.GetUserCurrentCommunityAsync(Guid.NewGuid());

        // assert
        Assert.That(current, Is.Null);
    }

    private static ApplicationUser CreateUser(string phone, string fullName) => new()
    {
        Id = Guid.NewGuid(),
        UserName = phone,
        PhoneNumber = phone,
        FullName = fullName,
        DateOfBirth = new DateOnly(1998, 5, 10)
    };
}
