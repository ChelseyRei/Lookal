using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa transactionservice (dual cash confirmation, paid transition, at history views)
[TestFixture]
public class TransactionServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static async Task<(Guid RequesterId, Guid HelperId, ErrandRequest Request)> SeedAwaitingPaymentRequestAsync(
        TestAppDbContext db)
    {
        var community = new Community("Kapitolyo", 14.57, 121.06, 2.0, "KAP-01", BaseUtc);
        var requesterId = Guid.NewGuid();
        var helperId = Guid.NewGuid();

        var request = new ErrandRequest(
            requesterId, community.Id, "Grocery run", "Buy eggs and milk",
            RequestCategory.Groceries, 14.57, 121.06, BaseUtc.AddHours(2), 80.00m, createdAtUtc: BaseUtc);

        request.AcceptByHelper(helperId, BaseUtc.AddMinutes(5));
        request.ConfirmHelper(requesterId, BaseUtc.AddMinutes(7));
        request.StartTask(helperId);
        request.MarkDelivered(helperId, BaseUtc.AddMinutes(30));
        request.ConfirmDelivery(requesterId);

        db.Set<Community>().Add(community);
        db.Set<ErrandRequest>().Add(request);
        await db.SaveChangesAsync();

        return (requesterId, helperId, request);
    }

    [Test]
    public async Task ConfirmCashPaymentAsync_WithOnlyOnePartyConfirmed_StaysUnpaid()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (requesterId, _, request) = await SeedAwaitingPaymentRequestAsync(db);
        var service = new TransactionService(db, new FixedTimeProvider(BaseUtc.AddMinutes(40)));

        // act - requester pa lng ung nagconfirm
        var result = await service.ConfirmCashPaymentAsync(request.Id, requesterId);

        // assert - dapat di pa paid at null pa ung paidatutc
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Value!.RequesterConfirmed, Is.True);
        Assert.That(result.Value.HelperConfirmed, Is.False);
        Assert.That(result.Value.IsFullyConfirmed, Is.False);
        Assert.That(result.Value.PaidAtUtc, Is.Null);
        Assert.That(request.Status, Is.EqualTo(RequestStatus.AwaitingPayment));
    }

    [Test]
    public async Task ConfirmCashPaymentAsync_WhenBothPartiesConfirm_StampsPaidAtAndTransitionsRequestToPaid()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (requesterId, helperId, request) = await SeedAwaitingPaymentRequestAsync(db);
        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(40));
        var service = new TransactionService(db, clock);

        // act - parehong nagconfirm si requester at helper
        await service.ConfirmCashPaymentAsync(request.Id, requesterId);
        clock.Advance(TimeSpan.FromMinutes(3));
        var finalResult = await service.ConfirmCashPaymentAsync(request.Id, helperId);

        // assert - paid na ung task at naka-stamp na ung paidatutc
        Assert.That(finalResult.Succeeded, Is.True);
        Assert.That(finalResult.Value!.IsFullyConfirmed, Is.True);
        Assert.That(finalResult.Value.PaidAtUtc, Is.EqualTo(BaseUtc.AddMinutes(43)));
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Paid));
    }

    [Test]
    public async Task ConfirmCashPaymentAsync_WhenOutsiderAttemptsConfirmation_ReturnsForbidden()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (_, _, request) = await SeedAwaitingPaymentRequestAsync(db);
        var service = new TransactionService(db, new FixedTimeProvider(BaseUtc.AddMinutes(40)));

        // act
        var result = await service.ConfirmCashPaymentAsync(request.Id, Guid.NewGuid());

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
    }

    [Test]
    public async Task GetPaymentHistory_SeparatesUserOwnHistoryFromAdminAllHistory()
    {
        // arrange - dalawang magkaibang task ng magkaibang users
        await using var db = TestAppDbContext.CreateInMemory();
        var (req1, helper1, task1) = await SeedAwaitingPaymentRequestAsync(db);
        var (req2, helper2, task2) = await SeedAwaitingPaymentRequestAsync(db);
        var service = new TransactionService(db, new FixedTimeProvider(BaseUtc.AddMinutes(40)));

        await service.ConfirmCashPaymentAsync(task1.Id, req1);
        await service.ConfirmCashPaymentAsync(task1.Id, helper1);
        await service.ConfirmCashPaymentAsync(task2.Id, req2);
        await service.ConfirmCashPaymentAsync(task2.Id, helper2);

        // act
        var user1History = await service.GetUserPaymentHistoryAsync(req1);
        var adminAllHistory = await service.GetAllPaymentHistoryForAdminAsync();

        // assert - sariling transaction lng makikita ni user1, pero lahat makikita ng admin
        Assert.That(user1History, Has.Count.EqualTo(1));
        Assert.That(user1History[0].RequestId, Is.EqualTo(task1.Id));
        Assert.That(adminAllHistory, Has.Count.EqualTo(2));
    }
}
