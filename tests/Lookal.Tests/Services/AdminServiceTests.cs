using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Moderation;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa adminservice (approve/reject verification at polymorphic moderation: dismiss, warn, suspend, remove)
[TestFixture]
public class AdminServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static AdminService CreateAdminService(TestAppDbContext db)
    {
        IModerationActionHandler[] handlers =
        [
            new DismissModerationHandler(),
            new WarnModerationHandler(db),
            new SuspendModerationHandler(db),
            new RemoveModerationHandler(db)
        ];

        return new AdminService(db, handlers, new FixedTimeProvider(BaseUtc));
    }

    [Test]
    public async Task ApproveAndRejectVerification_UpdatesUserStatusAndSendsNotification()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var adminId = Guid.NewGuid();
        var user1 = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171111111", PhoneNumber = "+639171111111", FullName = "User One", DateOfBirth = new DateOnly(1995, 1, 1), VerificationStatus = VerificationStatus.Pending };
        var user2 = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639172222222", PhoneNumber = "+639172222222", FullName = "User Two", DateOfBirth = new DateOnly(1995, 1, 1), VerificationStatus = VerificationStatus.Pending };

        var sub1 = new VerificationSubmission(user1.Id, "private/id1.jpg", "private/s1.png", BaseUtc);
        var sub2 = new VerificationSubmission(user2.Id, "private/id2.jpg", "private/s2.png", BaseUtc);

        db.Users.AddRange(user1, user2);
        db.Set<VerificationSubmission>().AddRange(sub1, sub2);
        await db.SaveChangesAsync();

        var service = CreateAdminService(db);

        // act
        var approveResult = await service.ApproveVerificationAsync(sub1.Id, adminId);
        var rejectResult = await service.RejectVerificationAsync(sub2.Id, adminId, "Blurry ID photo");

        // assert
        Assert.That(approveResult.Succeeded, Is.True);
        Assert.That(user1.VerificationStatus, Is.EqualTo(VerificationStatus.Verified));

        Assert.That(rejectResult.Succeeded, Is.True);
        Assert.That(user2.VerificationStatus, Is.EqualTo(VerificationStatus.Rejected));
        Assert.That(sub2.RejectionReason, Is.EqualTo("Blurry ID photo"));

        var notifications = db.Set<Notification>().ToList();
        Assert.That(notifications, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task ModerateReportAsync_DismissAndWarn_AppliesCorrectOutcome()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var adminId = Guid.NewGuid();
        var reporterId = Guid.NewGuid();
        var reportedUserId = Guid.NewGuid();

        var reportToDismiss = new Report(reporterId, ReportTargetType.User, reportedUserId, "Minor issue", createdAtUtc: BaseUtc);
        var reportToWarn = new Report(reporterId, ReportTargetType.User, reportedUserId, "Unpolite chat", createdAtUtc: BaseUtc);
        db.Set<Report>().AddRange(reportToDismiss, reportToWarn);
        await db.SaveChangesAsync();

        var service = CreateAdminService(db);

        // act
        var dismissRes = await service.ModerateReportAsync(reportToDismiss.Id, adminId, ReportStatus.Dismissed);
        var warnRes = await service.ModerateReportAsync(reportToWarn.Id, adminId, ReportStatus.Warned, "Please keep chat respectful.");

        // assert
        Assert.That(dismissRes.Succeeded, Is.True);
        Assert.That(reportToDismiss.Status, Is.EqualTo(ReportStatus.Dismissed));

        Assert.That(warnRes.Succeeded, Is.True);
        Assert.That(reportToWarn.Status, Is.EqualTo(ReportStatus.Warned));

        var warningNotifs = db.Set<Notification>().Where(n => n.UserId == reportedUserId && n.Type == NotificationType.AccountWarning).ToList();
        Assert.That(warningNotifs, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ModerateReportAsync_Suspend_SetsUserStatusToSuspended()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var adminId = Guid.NewGuid();
        var offender = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639179999999", PhoneNumber = "+639179999999", FullName = "Bad Actor", DateOfBirth = new DateOnly(1992, 3, 3) };
        var report = new Report(Guid.NewGuid(), ReportTargetType.User, offender.Id, "Scam attempt", createdAtUtc: BaseUtc);

        db.Users.Add(offender);
        db.Set<Report>().Add(report);
        await db.SaveChangesAsync();

        var service = CreateAdminService(db);

        // act
        var result = await service.ModerateReportAsync(report.Id, adminId, ReportStatus.Suspended);

        // assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(offender.Status, Is.EqualTo(AccountStatus.Suspended));
        Assert.That(report.Status, Is.EqualTo(ReportStatus.Suspended));
    }

    [Test]
    public async Task ModerateReportAsync_Remove_CancelsReportedErrandRequest()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var adminId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var communityId = Guid.NewGuid();

        var request = new ErrandRequest(
            requesterId, communityId, "Suspicious post", "Policy violation",
            RequestCategory.Other, 14.60, 121.05, BaseUtc.AddHours(2), 50.00m, createdAtUtc: BaseUtc);
        var report = new Report(Guid.NewGuid(), ReportTargetType.Request, request.Id, "Prohibited content", createdAtUtc: BaseUtc);

        db.Set<ErrandRequest>().Add(request);
        db.Set<Report>().Add(report);
        await db.SaveChangesAsync();

        var service = CreateAdminService(db);

        // act
        var result = await service.ModerateReportAsync(report.Id, adminId, ReportStatus.Removed);

        // assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Cancelled));
        Assert.That(report.Status, Is.EqualTo(ReportStatus.Removed));
    }

    [Test]
    public async Task ModerateReportAsync_OnMessageReport_WarnAndSuspendResolveMessageSender()
    {
        // arrange - message report pra siguradong nahahanap ung sender ng chat message
        await using var db = TestAppDbContext.CreateInMemory();
        var adminId = Guid.NewGuid();
        var reporterId = Guid.NewGuid();
        var sender = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639178888888",
            PhoneNumber = "+639178888888",
            FullName = "Rude Sender",
            DateOfBirth = new DateOnly(1993, 4, 4)
        };
        var message = new Message(Guid.NewGuid(), sender.Id, "Abusive chat message", BaseUtc);
        var warnReport = new Report(reporterId, ReportTargetType.Message, message.Id, "Harassment in chat", createdAtUtc: BaseUtc);
        var suspendReport = new Report(Guid.NewGuid(), ReportTargetType.Message, message.Id, "Threats in chat", createdAtUtc: BaseUtc);

        db.Users.Add(sender);
        db.Set<Message>().Add(message);
        db.Set<Report>().AddRange(warnReport, suspendReport);
        await db.SaveChangesAsync();

        var service = CreateAdminService(db);

        // act
        var warnRes = await service.ModerateReportAsync(warnReport.Id, adminId, ReportStatus.Warned, "Keep chat respectful.");
        var suspendRes = await service.ModerateReportAsync(suspendReport.Id, adminId, ReportStatus.Suspended);

        // assert
        Assert.That(warnRes.Succeeded, Is.True);
        Assert.That(warnReport.Status, Is.EqualTo(ReportStatus.Warned));
        Assert.That(suspendRes.Succeeded, Is.True);
        Assert.That(sender.Status, Is.EqualTo(AccountStatus.Suspended));
        Assert.That(suspendReport.Status, Is.EqualTo(ReportStatus.Suspended));

        var senderWarnings = db.Set<Notification>()
            .Where(n => n.UserId == sender.Id && n.Type == NotificationType.AccountWarning)
            .ToList();
        Assert.That(senderWarnings, Has.Count.EqualTo(2));
    }
}
