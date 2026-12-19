using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa chatservice (participant-only access, status gating, 24h post-completion window, at admin open-report rule)
[TestFixture]
public class ChatServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static async Task<(ApplicationUser Requester, ApplicationUser Helper, ApplicationUser Outsider, ErrandRequest Request)>
        SeedRequestAsync(TestAppDbContext db, bool confirmHelper = true)
    {
        var community = new Community("Riverside", 14.60, 121.05, 2.0, "RIV-01", BaseUtc);
        var requester = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171111111", PhoneNumber = "+639171111111", FullName = "Ana Requester", DateOfBirth = new DateOnly(1995, 1, 1), CommunityId = community.Id };
        var helper = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639172222222", PhoneNumber = "+639172222222", FullName = "Ben Helper", DateOfBirth = new DateOnly(1994, 2, 2), CommunityId = community.Id, VerificationStatus = VerificationStatus.Verified };
        var outsider = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639173333333", PhoneNumber = "+639173333333", FullName = "Carl Outsider", DateOfBirth = new DateOnly(1993, 3, 3), CommunityId = community.Id };

        var request = new ErrandRequest(
            requester.Id, community.Id, "Buy medicine", "Need paracetamol from pharmacy",
            RequestCategory.Medicine, 14.60, 121.05, BaseUtc.AddHours(2), 50.00m, createdAtUtc: BaseUtc);

        if (confirmHelper)
        {
            request.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(5));
            request.ConfirmHelper(requester.Id, BaseUtc.AddMinutes(7));
        }

        db.Set<Community>().Add(community);
        db.Users.AddRange(requester, helper, outsider);
        db.Set<ErrandRequest>().Add(request);
        await db.SaveChangesAsync();

        return (requester, helper, outsider, request);
    }

    [Test]
    public async Task SendMessageAsync_WhenTaskIsStillOpen_RejectsMessage()
    {
        // arrange - open pa lng ung request, wla pang confirmed helper
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, _, _, request) = await SeedRequestAsync(db, confirmHelper: false);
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
        var (_, _, outsider, request) = await SeedRequestAsync(db, confirmHelper: true);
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
        var (requester, helper, _, request) = await SeedRequestAsync(db, confirmHelper: true);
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
        var (requester, helper, _, request) = await SeedRequestAsync(db, confirmHelper: true);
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
    public async Task GetMessagesForAdminAsync_WithoutOpenReport_ReturnsForbidden()
    {
        // arrange - wla pang open report kaya bawal makita ng admin ung chat
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, _, _, request) = await SeedRequestAsync(db, confirmHelper: true);
        var service = new ChatService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));
        await service.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, "Private chat"));

        // act
        var adminView = await service.GetMessagesForAdminAsync(request.Id, Guid.NewGuid());

        // assert
        Assert.That(adminView.Succeeded, Is.False);
        Assert.That(adminView.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
    }

    [Test]
    public async Task GetMessagesForAdminAsync_WithOpenReport_AllowsReadOnlyTranscriptView()
    {
        // arrange - may open report na nakalink sa request kaya pwede nang i-audit ng admin
        await using var db = TestAppDbContext.CreateInMemory();
        var (requester, _, _, request) = await SeedRequestAsync(db, confirmHelper: true);
        var service = new ChatService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));
        await service.SendMessageAsync(requester.Id, new SendMessageDto(request.Id, "Evidence message"));

        db.Set<Report>().Add(new Report(
            requester.Id,
            ReportTargetType.Request,
            request.Id,
            "Dispute on item delivery",
            createdAtUtc: BaseUtc.AddMinutes(15)));
        await db.SaveChangesAsync();

        // act
        var adminView = await service.GetMessagesForAdminAsync(request.Id, Guid.NewGuid());

        // assert
        Assert.That(adminView.Succeeded, Is.True);
        Assert.That(adminView.Value, Has.Count.EqualTo(1));
        Assert.That(adminView.Value![0].Body, Is.EqualTo("Evidence message"));
    }
}
