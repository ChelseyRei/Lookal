using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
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
}
