using Lookal.Web.Models;
using NUnit.Framework;

namespace Lookal.Tests.Domain;

// nunit tests pra sa encapsulation at state machine ng errandrequest (arrange-act-assert)
[TestFixture]
public class ErrandRequestLifecycleTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);
    private static readonly Guid RequesterId = Guid.NewGuid();
    private static readonly Guid HelperId = Guid.NewGuid();
    private static readonly Guid OtherHelperId = Guid.NewGuid();
    private static readonly Guid CommunityId = Guid.NewGuid();

    private static ErrandRequest CreateOpenRequest(DateTime? deadlineUtc = null) =>
        new(
            requesterId: RequesterId,
            communityId: CommunityId,
            title: "Pick up prescription",
            description: "Collect maintenance tablets from pharmacy",
            category: RequestCategory.Medicine,
            lat: 14.5995,
            lng: 120.9842,
            deadlineUtc: deadlineUtc ?? BaseUtc.AddHours(2),
            fee: 50.00m,
            itemBudget: 250.00m,
            exactAddress: "Unit 4B, 18 Acacia St., Brgy. Kapitolyo",
            createdAtUtc: BaseUtc);

    // ---------- happy path ng buong task lifecycle ----------

    [Test]
    public void FullLifecycle_ValidTransitions_ReachesCompletedStatus()
    {
        // arrange - gawa muna ng open request
        var request = CreateOpenRequest();

        // act & assert: open -> pendingconfirmation (nakatago pa ung exact address sa helper)
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));
        Assert.That(request.Status, Is.EqualTo(RequestStatus.PendingConfirmation));
        Assert.That(request.HelperId, Is.EqualTo(HelperId));
        Assert.That(request.CanViewExactAddress(HelperId), Is.False);

        // act & assert: pendingconfirmation -> accepted (within 5 mins, kita na ung exact address)
        request.ConfirmHelper(RequesterId, BaseUtc.AddMinutes(9));
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Accepted));
        Assert.That(request.CanViewExactAddress(HelperId), Is.True);

        // act & assert: accepted -> inprogress
        request.StartTask(HelperId);
        Assert.That(request.Status, Is.EqualTo(RequestStatus.InProgress));

        // act & assert: inprogress -> delivered
        request.MarkDelivered(HelperId, BaseUtc.AddMinutes(40));
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Delivered));
        Assert.That(request.DeliveredAtUtc, Is.EqualTo(BaseUtc.AddMinutes(40)));

        // act & assert: delivered -> awaitingpayment
        request.ConfirmDelivery(RequesterId);
        Assert.That(request.Status, Is.EqualTo(RequestStatus.AwaitingPayment));

        // act & assert: awaitingpayment -> paid -> completed
        request.MarkPaid();
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Paid));

        request.Complete(BaseUtc.AddMinutes(50));
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Completed));
        Assert.That(request.CompletedAtUtc, Is.EqualTo(BaseUtc.AddMinutes(50)));
    }

    // ---------- invalid transition guardrails (dapat mag-throw ng exception) ----------

    [Test]
    public void AcceptByHelper_WhenHelperIsRequester_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest();

        // act & assert - bawal tanggapin ng requester ung sarili nyang task
        Assert.Throws<InvalidOperationException>(() =>
            request.AcceptByHelper(RequesterId, BaseUtc.AddMinutes(5)));
    }

    [Test]
    public void AcceptByHelper_WhenAlreadyClaimedByAnotherHelper_ThrowsInvalidOperationException()
    {
        // arrange - nauna nang kinuha ng unang helper ung request
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));

        // act & assert - bawal na kunin ng pangalawang helper
        Assert.Throws<InvalidOperationException>(() =>
            request.AcceptByHelper(OtherHelperId, BaseUtc.AddMinutes(6)));
    }

    [Test]
    public void AcceptByHelper_WhenDeadlineHasPassed_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest(deadlineUtc: BaseUtc.AddMinutes(30));

        // act & assert
        Assert.Throws<InvalidOperationException>(() =>
            request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(31)));
    }

    [Test]
    public void ConfirmHelper_After5MinuteWindowExpires_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));

        // act & assert - lagpas na ng 1 second sa 5-minute window
        Assert.Throws<InvalidOperationException>(() =>
            request.ConfirmHelper(RequesterId, BaseUtc.AddMinutes(10).AddSeconds(1)));
    }

    [Test]
    public void ConfirmHelper_ByNonRequester_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));

        // act & assert
        Assert.Throws<InvalidOperationException>(() =>
            request.ConfirmHelper(OtherHelperId, BaseUtc.AddMinutes(6)));
    }

    [Test]
    public void StartTask_BeforeRequesterConfirms_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));

        // act & assert
        Assert.Throws<InvalidOperationException>(() => request.StartTask(HelperId));
    }

    [Test]
    public void MarkDelivered_WhenNotInProgress_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));
        request.ConfirmHelper(RequesterId, BaseUtc.AddMinutes(6));

        // act & assert
        Assert.Throws<InvalidOperationException>(() =>
            request.MarkDelivered(HelperId, BaseUtc.AddMinutes(20)));
    }

    // ---------- exit at timeout paths (decline, 5-min release, 24-hr auto-confirm, cancel, expire) ----------

    [Test]
    public void DeclineHelper_WhenPendingConfirmation_ReopensRequestAndClearsHelper()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));

        // act
        request.DeclineHelper(RequesterId);

        // assert
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Open));
        Assert.That(request.HelperId, Is.Null);
        Assert.That(request.AcceptedAtUtc, Is.Null);
    }

    [Test]
    public void ReleaseExpiredConfirmation_After5Minutes_ReopensRequest()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));

        // act
        request.ReleaseExpiredConfirmation(BaseUtc.AddMinutes(10).AddSeconds(1));

        // assert
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Open));
        Assert.That(request.HelperId, Is.Null);
    }

    [Test]
    public void AutoConfirmDelivery_Before24Hours_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));
        request.ConfirmHelper(RequesterId, BaseUtc.AddMinutes(6));
        request.StartTask(HelperId);
        request.MarkDelivered(HelperId, BaseUtc.AddMinutes(30));

        // act & assert
        Assert.Throws<InvalidOperationException>(() =>
            request.AutoConfirmDelivery(BaseUtc.AddMinutes(30).AddHours(23).AddMinutes(59)));
    }

    [Test]
    public void AutoConfirmDelivery_At24Hours_TransitionsToAwaitingPayment()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));
        request.ConfirmHelper(RequesterId, BaseUtc.AddMinutes(6));
        request.StartTask(HelperId);
        request.MarkDelivered(HelperId, BaseUtc.AddMinutes(30));

        // act
        request.AutoConfirmDelivery(BaseUtc.AddMinutes(30).AddHours(24));

        // assert
        Assert.That(request.Status, Is.EqualTo(RequestStatus.AwaitingPayment));
    }

    [Test]
    public void Cancel_AfterDelivered_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest();
        request.AcceptByHelper(HelperId, BaseUtc.AddMinutes(5));
        request.ConfirmHelper(RequesterId, BaseUtc.AddMinutes(6));
        request.StartTask(HelperId);
        request.MarkDelivered(HelperId, BaseUtc.AddMinutes(30));

        // act & assert
        Assert.Throws<InvalidOperationException>(() => request.Cancel(RequesterId));
    }

    [Test]
    public void Expire_WhenOpenAndPastDeadline_TransitionsToExpired()
    {
        // arrange
        var request = CreateOpenRequest(deadlineUtc: BaseUtc.AddHours(1));

        // act
        request.Expire(BaseUtc.AddHours(1));

        // assert
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Expired));
    }

    [Test]
    public void Expire_BeforeDeadline_ThrowsInvalidOperationException()
    {
        // arrange
        var request = CreateOpenRequest(deadlineUtc: BaseUtc.AddHours(1));

        // act & assert
        Assert.Throws<InvalidOperationException>(() => request.Expire(BaseUtc.AddMinutes(59)));
    }

    // ---------- encapsulation tests ng ibang domain entities ----------

    [Test]
    public void Transaction_OnlyStampsPaidAtUtc_WhenBothRequesterAndHelperConfirm()
    {
        // arrange
        var transaction = new Transaction(Guid.NewGuid(), 50.00m, PaymentMethod.Cash, BaseUtc);

        // act - requester pa lng ung nagconfirm
        transaction.ConfirmByRequester(BaseUtc.AddMinutes(10));

        // assert - dapat null pa ung paidatutc
        Assert.That(transaction.IsFullyConfirmed, Is.False);
        Assert.That(transaction.PaidAtUtc, Is.Null);

        // act - nagconfirm na din si helper
        var paidTime = BaseUtc.AddMinutes(12);
        transaction.ConfirmByHelper(paidTime);

        // assert - parehong confirmed na kaya may paidatutc na
        Assert.That(transaction.IsFullyConfirmed, Is.True);
        Assert.That(transaction.PaidAtUtc, Is.EqualTo(paidTime));
    }

    [Test]
    public void Rating_WithOutOfRangeStars_ThrowsArgumentOutOfRangeException()
    {
        // arrange & act & assert - bawal ung stars na lampas sa 1-5
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Rating(Guid.NewGuid(), RequesterId, HelperId, stars: 6));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new Rating(Guid.NewGuid(), RequesterId, HelperId, stars: 0));
    }

    [Test]
    public void UserBlock_SelfBlock_ThrowsInvalidOperationException()
    {
        // arrange & act & assert - bawal i-block ung sarili
        Assert.Throws<InvalidOperationException>(() =>
            new UserBlock(RequesterId, RequesterId));
    }
}
