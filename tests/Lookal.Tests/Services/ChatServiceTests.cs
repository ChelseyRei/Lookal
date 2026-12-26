using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Microsoft.AspNetCore.Identity;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa chatservice (participant-only access, status gating, 24h post-payment/completion window, at admin open-report + rbac rule)
[TestFixture]
public class ChatServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static async Task<(ApplicationUser Requester, ApplicationUser Helper, ApplicationUser Outsider, Guid AdminId, ErrandRequest Request)>
        SeedRequestAsync(TestAppDbContext db, bool confirmHelper = true)
    {
        var community = new Community("Riverside", 14.60, 121.05, 2.0, "RIV-01", BaseUtc);
        var requester = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171111111", PhoneNumber = "+639171111111", FullName = "Ana Requester", DateOfBirth = new DateOnly(1995, 1, 1), CommunityId = community.Id };
        var helper = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639172222222", PhoneNumber = "+639172222222", FullName = "Ben Helper", DateOfBirth = new DateOnly(1994, 2, 2), CommunityId = community.Id, VerificationStatus = VerificationStatus.Verified };
        var outsider = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639173333333", PhoneNumber = "+639173333333", FullName = "Carl Outsider", DateOfBirth = new DateOnly(1993, 3, 3), CommunityId = community.Id };
        var admin = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639170000001", PhoneNumber = "+639170000001", FullName = "Lookal Admin", DateOfBirth = new DateOnly(1990, 1, 1) };

        var adminRole = new IdentityRole<Guid>(DbInitializer.AdminRoleName)
        {
            Id = Guid.NewGuid(),
            NormalizedName = DbInitializer.AdminRoleName.ToUpperInvariant()
        };

        var request = new ErrandRequest(
            requester.Id, community.Id, "Buy medicine", "Need paracetamol from pharmacy",
            RequestCategory.Medicine, 14.60, 121.05, BaseUtc.AddHours(2), 50.00m, createdAtUtc: BaseUtc);

        if (confirmHelper)
        {
            request.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(5));
            request.ConfirmHelper(requester.Id, BaseUtc.AddMinutes(7));
        }

        db.Set<Community>().Add(community);
        db.Roles.Add(adminRole);
        db.Users.AddRange(requester, helper, outsider, admin);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = admin.Id, RoleId = adminRole.Id });
        db.Set<ErrandRequest>().Add(request);
        await db.SaveChangesAsync();

        return (requester, helper, outsider, admin.Id, request);
    }

    [Test]
    public async Task SendMessageAsync_WhenTaskIsStillOpen_RejectsMessage()
    {
        // arrange - open pa lng ung request, wla pang confirmed helper
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, _, _, _, request) = await SeedRequestAsync(db, confirmHelper: false);
        var service = new ChatService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));

        // act
        var result = await service.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, "Hello?"));

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("CHAT_CLOSED"));
    }

    [Test]
    public async Task SendAndGetMessagesAsync_WhenOutsiderTriesToAccess_ReturnsForbidden()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (_, _, outsider, _, request) = await SeedRequestAsync(db, confirmHelper: true);
        var service = new ChatService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));

        // act
        var sendResult = await service.SendMessageAsync(outsider.Id, new SendMessageDto(request.Id, "Snoop message"));
        var viewResult = await service.GetMessagesAsync(request.Id, outsider.Id);

        // assert
        Assert.That(sendResult.Succeeded, Is.False);
        Assert.That(sendResult.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
        Assert.That(viewResult.Succeeded, Is.False);
        Assert.That(viewResult.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
    }

    [Test]
    public async Task SendAndGetMessagesAsync_WhenAccepted_AllowsParticipantsInChronologicalOrder()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, helper, _, _, request) = await SeedRequestAsync(db, confirmHelper: true);
        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(10));
        var service = new ChatService(db, clock);

        // act - nagpalitan ng message si requester at helper
        await service.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, "On the way na po?"));
        clock.Advance(TimeSpan.FromMinutes(2));
        await service.SendMessageAsync(helper.Id, new SendMessageDto(request.Id, "Yes po, nasa pharmacy na."));
        var chat = await service.GetMessagesAsync(request.Id, requester.Id);

        // assert
        Assert.That(chat.Succeeded, Is.True);
        Assert.That(chat.Value, Has.Count.EqualTo(2));
        Assert.That(chat.Value![0].Body, Is.EqualTo("On the way na po?"));
        Assert.That(chat.Value[1].Body, Is.EqualTo("Yes po, nasa pharmacy na."));
    }

    [Test]
    public async Task SendMessageAsync_After24HoursPostCompletion_ClosesChat()
    {
        // arrange - tapos na ung buong task at lagpas na ng 24 hrs
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, helper, _, _, request) = await SeedRequestAsync(db, confirmHelper: true);
        request.StartTask(helper.Id);
        request.MarkDelivered(helper.Id, BaseUtc.AddMinutes(30));
        request.ConfirmDelivery(requester.Id);
        request.MarkPaid();
        request.Complete(BaseUtc.AddHours(1));
        await db.SaveChangesAsync();

        var after24h = BaseUtc.AddHours(25).AddSeconds(1);
        var service = new ChatService(db, new FixedTimeProvider(after24h));

        // act
        var result = await service.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, "Late message"));

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("CHAT_EXPIRED"));
    }

    [Test]
    public async Task SendMessageAsync_WhenTaskStaysPaidWithoutMutualRatings_ClosesChat24HoursAfterPaidAtUtc()
    {
        // arrange - option b: paid na ung task pero di nag-rate ung isang party, dapat magsara pa din ung chat 24 hrs after paidatutc
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, helper, _, _, request) = await SeedRequestAsync(db, confirmHelper: true);
        request.StartTask(helper.Id);
        request.MarkDelivered(helper.Id, BaseUtc.AddMinutes(30));
        request.ConfirmDelivery(requester.Id);

        var paidTime = BaseUtc.AddMinutes(45);
        var tx = new Transaction(request.Id, request.Fee, PaymentMethod.Cash, paidTime);
        tx.ConfirmByRequester(paidTime);
        tx.ConfirmByHelper(paidTime);
        request.MarkPaid();
        db.Set<Transaction>().Add(tx);
        await db.SaveChangesAsync();

        var within24h = new ChatService(db, new FixedTimeProvider(paidTime.AddHours(24)));
        var after24h = new ChatService(db, new FixedTimeProvider(paidTime.AddHours(24).AddSeconds(1)));

        // act
        var allowedAtExactBoundary = await within24h.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, "Thanks!"));
        var expiredAfterBoundary = await after24h.SendMessageAsync(helper.Id, new SendMessageDto(request.Id, "Too late"));

        // assert
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Paid));
        Assert.That(allowedAtExactBoundary.Succeeded, Is.True);
        Assert.That(expiredAfterBoundary.Succeeded, Is.False);
        Assert.That(expiredAfterBoundary.Errors[0].Code, Is.EqualTo("CHAT_EXPIRED"));
    }

    [Test]
    public async Task GetMessagesForAdminAsync_WithoutOpenReportOrNonAdmin_ReturnsForbidden()
    {
        // arrange - wla pang open report o di admin ung caller kaya bawal makita ung chat
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, _, outsider, adminId, request) = await SeedRequestAsync(db, confirmHelper: true);
        var service = new ChatService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));
        await service.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, "Private chat"));

        // act
        var adminWithoutReport = await service.GetMessagesForAdminAsync(request.Id, adminId);

        db.Set<Report>().Add(new Report(requester.Id, ReportTargetType.Request, request.Id, "Dispute", createdAtUtc: BaseUtc.AddMinutes(11)));
        await db.SaveChangesAsync();

        var nonAdminWithReport = await service.GetMessagesForAdminAsync(request.Id, outsider.Id);

        // assert
        Assert.That(adminWithoutReport.Succeeded, Is.False);
        Assert.That(adminWithoutReport.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
        Assert.That(nonAdminWithReport.Succeeded, Is.False);
        Assert.That(nonAdminWithReport.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
    }

    [Test]
    public async Task GetMessagesForAdminAsync_WithOpenRequestOrMessageReport_AllowsReadOnlyTranscriptView()
    {
        // arrange - may open report na nakalink sa message kaya pwede nang i-audit ng admin
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, helper, _, adminId, request) = await SeedRequestAsync(db, confirmHelper: true);
        var service = new ChatService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));
        var sent = await service.SendMessageAsync(helper.Id, new SendMessageDto(request.Id, "Evidence message"));

        db.Set<Report>().Add(new Report(
            requester.Id,
            ReportTargetType.Message,
            sent.Value!.Id,
            "Abusive chat message",
            createdAtUtc: BaseUtc.AddMinutes(15)));
        await db.SaveChangesAsync();

        // act
        var adminView = await service.GetMessagesForAdminAsync(request.Id, adminId);

        // assert
        Assert.That(adminView.Succeeded, Is.True);
        Assert.That(adminView.Value, Has.Count.EqualTo(1));
        Assert.That(adminView.Value![0].Body, Is.EqualTo("Evidence message"));
    }

    [Test]
    public async Task SendMessageAsync_ValidatesEmptyOversizedAndSuspendedSender()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, helper, _, _, request) = await SeedRequestAsync(db, confirmHelper: true);
        helper.Status = AccountStatus.Suspended;
        await db.SaveChangesAsync();

        var service = new ChatService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));

        // act
        var emptyRes = await service.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, "   "));
        var longRes = await service.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, new string('x', ChatService.MaxMessageLength + 1)));
        var suspendedRes = await service.SendMessageAsync(helper.Id, new SendMessageDto(request.Id, "Hello"));

        // assert
        Assert.That(emptyRes.Succeeded, Is.False);
        Assert.That(emptyRes.Errors[0].Code, Is.EqualTo("EMPTY_MESSAGE"));
        Assert.That(longRes.Succeeded, Is.False);
        Assert.That(longRes.Errors[0].Code, Is.EqualTo("MESSAGE_TOO_LONG"));
        Assert.That(suspendedRes.Succeeded, Is.False);
        Assert.That(suspendedRes.Errors[0].Code, Is.EqualTo("E-501"));
    }
}
