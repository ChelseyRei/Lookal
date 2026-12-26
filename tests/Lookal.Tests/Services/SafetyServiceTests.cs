using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Identity;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa safetyservice (user/request/message reporting, target validation, duplicate report check, self-block, at block/unblock)
[TestFixture]
public class SafetyServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static ApplicationUser CreateUser(string phone, string name) =>
        new()
        {
            Id = Guid.NewGuid(),
            UserName = phone,
            PhoneNumber = phone,
            FullName = name,
            DateOfBirth = new DateOnly(1995, 1, 1),
            Status = AccountStatus.Active
        };

    [Test]
    public async Task SubmitReportAsync_WhenDuplicateOpenReportForSameTarget_ReturnsDuplicateError()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var reporter = CreateUser("+639171111111", "Reporter");
        var target = CreateUser("+639172222222", "Target");
        db.Users.AddRange(reporter, target);
        await db.SaveChangesAsync();

        var service = new SafetyService(db, new FixedTimeProvider(BaseUtc));
        var dto = new SubmitReportDto(ReportTargetType.User, target.Id, "Harassment", "Rude messages");

        var first = await service.SubmitReportAsync(reporter.Id, dto);

        // act - magsusubmit ulit ung parehong reporter sa parehong target habang open pa ung unang report
        var second = await service.SubmitReportAsync(reporter.Id, dto);

        // assert
        Assert.That(first.Succeeded, Is.True);
        Assert.That(second.Succeeded, Is.False);
        Assert.That(second.Errors[0].Code, Is.EqualTo("DUPLICATE_REPORT"));
    }

    [Test]
    public async Task SubmitReportAsync_MessageTarget_AllowsTaskParticipantAndNotifiesAdmins_ButRejectsOutsiderAndSelf()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var requester = CreateUser("+639171111111", "Ana Requester");
        var helper = CreateUser("+639172222222", "Ben Helper");
        var outsider = CreateUser("+639173333333", "Carl Outsider");
        var admin = CreateUser("+639170000001", "Lookal Admin");
        var adminRole = new IdentityRole<Guid>(DbInitializer.AdminRoleName)
        {
            Id = Guid.NewGuid(),
            NormalizedName = DbInitializer.AdminRoleName.ToUpperInvariant()
        };

        var request = new ErrandRequest(
            requester.Id, Guid.NewGuid(), "Buy medicine", "Details",
            RequestCategory.Medicine, 14.60, 121.05, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        request.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(1));
        request.ConfirmHelper(requester.Id, BaseUtc.AddMinutes(2));

        var message = new Message(request.Id, helper.Id, "Inappropriate chat message", BaseUtc.AddMinutes(5));

        db.Roles.Add(adminRole);
        db.Users.AddRange(requester, helper, outsider, admin);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = admin.Id, RoleId = adminRole.Id });
        db.Set<ErrandRequest>().Add(request);
        db.Set<Message>().Add(message);
        await db.SaveChangesAsync();

        var service = new SafetyService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));

        // act
        var selfReport = await service.SubmitReportAsync(helper.Id, new SubmitReportDto(ReportTargetType.Message, message.Id, "Test"));
        var outsiderReport = await service.SubmitReportAsync(outsider.Id, new SubmitReportDto(ReportTargetType.Message, message.Id, "Snoop"));
        var participantReport = await service.SubmitReportAsync(requester.Id, new SubmitReportDto(ReportTargetType.Message, message.Id, "Harassment"));

        // assert
        Assert.That(selfReport.Succeeded, Is.False);
        Assert.That(selfReport.Errors[0].Code, Is.EqualTo("SELF_REPORT"));

        Assert.That(outsiderReport.Succeeded, Is.False);
        Assert.That(outsiderReport.Errors[0].Code, Is.EqualTo("FORBIDDEN"));

        Assert.That(participantReport.Succeeded, Is.True);
        Assert.That(participantReport.Value!.TargetType, Is.EqualTo(ReportTargetType.Message));

        var adminNotifs = db.Set<Notification>()
            .Where(n => n.UserId == admin.Id && n.Type == NotificationType.ReportSubmitted)
            .ToList();
        Assert.That(adminNotifs, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task SubmitReportAsync_RejectsMissingTargetsAndOwnRequest()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var requester = CreateUser("+639171111111", "Ana");
        var ownRequest = new ErrandRequest(
            requester.Id, Guid.NewGuid(), "Own request", "Details",
            RequestCategory.Errands, 14.60, 121.05, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);

        db.Users.Add(requester);
        db.Set<ErrandRequest>().Add(ownRequest);
        await db.SaveChangesAsync();

        var service = new SafetyService(db, new FixedTimeProvider(BaseUtc));

        // act
        var missingUser = await service.SubmitReportAsync(requester.Id, new SubmitReportDto(ReportTargetType.User, Guid.NewGuid(), "Spam"));
        var missingReq = await service.SubmitReportAsync(requester.Id, new SubmitReportDto(ReportTargetType.Request, Guid.NewGuid(), "Spam"));
        var missingMsg = await service.SubmitReportAsync(requester.Id, new SubmitReportDto(ReportTargetType.Message, Guid.NewGuid(), "Spam"));
        var selfReq = await service.SubmitReportAsync(requester.Id, new SubmitReportDto(ReportTargetType.Request, ownRequest.Id, "Self"));

        // assert
        Assert.That(missingUser.Errors[0].Code, Is.EqualTo("NOT_FOUND"));
        Assert.That(missingReq.Errors[0].Code, Is.EqualTo("NOT_FOUND"));
        Assert.That(missingMsg.Errors[0].Code, Is.EqualTo("NOT_FOUND"));
        Assert.That(selfReq.Errors[0].Code, Is.EqualTo("SELF_REPORT"));
    }

    [Test]
    public async Task BlockUserAsync_RejectsSelfBlockAndNonExistentUser()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var blocker = CreateUser("+639171111111", "Ana");
        db.Users.Add(blocker);
        await db.SaveChangesAsync();

        var service = new SafetyService(db, new FixedTimeProvider(BaseUtc));

        // act
        var selfResult = await service.BlockUserAsync(blocker.Id, blocker.Id);
        var missingResult = await service.BlockUserAsync(blocker.Id, Guid.NewGuid());

        // assert
        Assert.That(selfResult.Succeeded, Is.False);
        Assert.That(selfResult.Errors[0].Code, Is.EqualTo("SELF_BLOCK"));
        Assert.That(missingResult.Succeeded, Is.False);
        Assert.That(missingResult.Errors[0].Code, Is.EqualTo("NOT_FOUND"));
    }

    [Test]
    public async Task BlockAndUnblockUserAsync_UpdatesBlockedUsersListAndUnblockIsIdempotent()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var blocker = CreateUser("+639171111111", "Ana");
        var target = CreateUser("+639172222222", "Ben");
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
