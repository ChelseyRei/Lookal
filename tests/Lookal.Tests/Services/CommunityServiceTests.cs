using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Identity;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa communityservice (invite code, unique checks, active status, admin edit/reactivate, at admin join restriction)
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
    public async Task JoinCommunityAsync_WhenCommunityIsActive_AssignsUserCommunityId_ButRejectsAdminsAndSuspendedUsers()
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
        var suspendedUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639171234568",
            PhoneNumber = "+639171234568",
            FullName = "Suspended",
            DateOfBirth = new DateOnly(1998, 5, 10),
            Status = AccountStatus.Suspended
        };
        var adminUser = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639170000001",
            PhoneNumber = "+639170000001",
            FullName = "Admin",
            DateOfBirth = new DateOnly(1990, 1, 1)
        };
        var adminRole = new IdentityRole<Guid>(DbInitializer.AdminRoleName)
        {
            Id = Guid.NewGuid(),
            NormalizedName = DbInitializer.AdminRoleName.ToUpperInvariant()
        };

        db.Roles.Add(adminRole);
        db.Users.AddRange(user, suspendedUser, adminUser);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = adminUser.Id, RoleId = adminRole.Id });
        await db.SaveChangesAsync();

        // act
        var joinResult = await service.JoinCommunityAsync(user.Id, "gh-100");
        var suspendedResult = await service.JoinCommunityAsync(suspendedUser.Id, "gh-100");
        var adminResult = await service.JoinCommunityAsync(adminUser.Id, "gh-100");

        // assert
        Assert.That(joinResult.Succeeded, Is.True);
        Assert.That(user.CommunityId, Is.EqualTo(created.Value!.Id));
        Assert.That(suspendedResult.Succeeded, Is.False);
        Assert.That(suspendedResult.Errors[0].Code, Is.EqualTo("E-501"));
        Assert.That(adminResult.Succeeded, Is.False);
        Assert.That(adminResult.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
    }

    [Test]
    public async Task JoinCommunityAsync_WhenCommunityIsDeactivated_RejectsJoin_UntilReactivated()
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
        var inactiveJoin = await service.JoinCommunityAsync(user.Id, "OLD-01");
        var activateRes = await service.ActivateCommunityAsync(created.Value.Id);
        var activeJoin = await service.JoinCommunityAsync(user.Id, "OLD-01");

        // assert
        Assert.That(inactiveJoin.Succeeded, Is.False);
        Assert.That(inactiveJoin.Errors[0].Code, Is.EqualTo("INACTIVE"));
        Assert.That(activateRes.Succeeded, Is.True);
        Assert.That(activeJoin.Succeeded, Is.True);
    }

    [Test]
    public async Task UpdateCommunityAsync_AndFindByInviteCodeAsync_ValidateDuplicatesAndUpdateDetails()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new CommunityService(db, new FixedTimeProvider(BaseUtc));
        var commA = await service.CreateCommunityAsync(new CreateCommunityDto("Area A", 14.60, 121.05, 2.0, "AREA-A"));
        await service.CreateCommunityAsync(new CreateCommunityDto("Area B", 14.61, 121.06, 2.0, "AREA-B"));

        // act
        var dupName = await service.UpdateCommunityAsync(commA.Value!.Id, new UpdateCommunityDto("area b", 14.60, 121.05, 2.5, "AREA-A"));
        var dupCode = await service.UpdateCommunityAsync(commA.Value.Id, new UpdateCommunityDto("Area A Updated", 14.60, 121.05, 2.5, "area-b"));
        var validUpdate = await service.UpdateCommunityAsync(commA.Value.Id, new UpdateCommunityDto("Area A Updated", 14.62, 121.07, 3.5, "area-a2"));
        var found = await service.FindByInviteCodeAsync("  area-a2 ");

        // assert
        Assert.That(dupName.Succeeded, Is.False);
        Assert.That(dupName.Errors[0].Code, Is.EqualTo("DUPLICATE_NAME"));
        Assert.That(dupCode.Succeeded, Is.False);
        Assert.That(dupCode.Errors[0].Code, Is.EqualTo("DUPLICATE_CODE"));
        Assert.That(validUpdate.Succeeded, Is.True);
        Assert.That(found, Is.Not.Null);
        Assert.That(found!.Name, Is.EqualTo("Area A Updated"));
        Assert.That(found.RadiusKm, Is.EqualTo(3.5));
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
}
