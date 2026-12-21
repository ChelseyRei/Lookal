using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa safetyservice (duplicate report check, bawal self-block, at block/unblock flow)
[TestFixture]
public class SafetyServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    [Test]
    public async Task SubmitReportAsync_WhenDuplicateOpenReportForSameTarget_ReturnsDuplicateError()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new SafetyService(db, new FixedTimeProvider(BaseUtc));
        var reporterId = Guid.NewGuid();
        var targetUserId = Guid.NewGuid();
        var dto = new SubmitReportDto(ReportTargetType.User, targetUserId, "Harassment", "Rude messages");

        var first = await service.SubmitReportAsync(reporterId, dto);

        // act - magsusubmit ulit ung parehong reporter sa parehong target habang open pa ung unang report
        var second = await service.SubmitReportAsync(reporterId, dto);

        // assert
        Assert.That(first.Succeeded, Is.True);
        Assert.That(second.Succeeded, Is.False);
        Assert.That(second.Errors[0].Code, Is.EqualTo("DUPLICATE_REPORT"));
    }

    [Test]
    public async Task BlockUserAsync_WhenBlockingSelf_ReturnsSelfBlockError()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var service = new SafetyService(db, new FixedTimeProvider(BaseUtc));
        var userId = Guid.NewGuid();

        // act
        var result = await service.BlockUserAsync(userId, userId);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("SELF_BLOCK"));
    }

    [Test]
    public async Task BlockAndUnblockUserAsync_UpdatesBlockedUsersListAndUnblockIsIdempotent()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var blocker = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171111111", PhoneNumber = "+639171111111", FullName = "Ana", DateOfBirth = new DateOnly(1995, 1, 1) };
        var target = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639172222222", PhoneNumber = "+639172222222", FullName = "Ben", DateOfBirth = new DateOnly(1994, 2, 2) };
        db.Users.AddRange(blocker, target);
        await db.SaveChangesAsync();

        var service = new SafetyService(db, new FixedTimeProvider(BaseUtc));

        // act & assert - block
        var blockResult = await service.BlockUserAsync(blocker.Id, target.Id);
        var blockedList = await service.GetBlockedUsersAsync(blocker.Id);
        Assert.That(blockResult.Succeeded, Is.True);
        Assert.That(blockedList, Has.Count.EqualTo(1));
        Assert.That(blockedList[0].BlockedUserId, Is.EqualTo(target.Id));

        // act & assert - unblock + second unblock (idempotent)
        var unblock1 = await service.UnblockUserAsync(blocker.Id, target.Id);
        var unblock2 = await service.UnblockUserAsync(blocker.Id, target.Id);
        var afterUnblock = await service.GetBlockedUsersAsync(blocker.Id);

        Assert.That(unblock1.Succeeded, Is.True);
        Assert.That(unblock2.Succeeded, Is.True);
        Assert.That(afterUnblock, Is.Empty);
    }
}
