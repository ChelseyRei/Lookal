using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Validation;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa tasklifecycleprocessor (5-min confirm timeout, deadline expire, 24-hr delivered auto-confirm + boundary checks)
[TestFixture]
public class TaskLifecycleProcessorTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static TaskLifecycleProcessor CreateProcessor(TestAppDbContext db, FixedTimeProvider clock)
    {
        var validator = new RequestValidator(Array.Empty<ITaskValidationRule>(), clock);
        var requestService = new RequestService(db, validator, clock);
        return new TaskLifecycleProcessor(requestService);
    }

    [Test]
    public async Task RunSweepAsync_JustBeforeEachCutoff_DoesNotModifyAnyRequest()
    {
        // arrange - lahat ng 3 requests ay 1 second bago ung cutoff nila (boundary check)
        await using var db = TestAppDbContext.CreateInMemory();
        var communityId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var helperId = Guid.NewGuid();

        // 1) pending confirmation accepted at BaseUtc (5-min cutoff = BaseUtc + 5m)
        var pendingReq = new ErrandRequest(requesterId, communityId, "Pending", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(30), 50m, createdAtUtc: BaseUtc);
        pendingReq.AcceptByHelper(helperId, BaseUtc);

        // 2) open request na may deadline at BaseUtc + 5m
        var openReq = new ErrandRequest(requesterId, communityId, "Open", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddMinutes(5), 50m, createdAtUtc: BaseUtc);

        // 3) delivered request at BaseUtc (24-hr cutoff = BaseUtc + 24h)
        var deliveredReq = new ErrandRequest(requesterId, communityId, "Delivered", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(30), 50m, createdAtUtc: BaseUtc);
        deliveredReq.AcceptByHelper(helperId, BaseUtc);
        deliveredReq.ConfirmHelper(requesterId, BaseUtc);
        deliveredReq.StartTask(helperId);
        deliveredReq.MarkDelivered(helperId, BaseUtc);

        db.Set<ErrandRequest>().AddRange(pendingReq, openReq, deliveredReq);
        await db.SaveChangesAsync();

        // act - patakbuhin sa BaseUtc + 4m59s (bago pa mag-5 mins at bago mag-24 hrs)
        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(4).AddSeconds(59));
        var processor = CreateProcessor(db, clock);
        var result = await processor.RunSweepAsync();

        // assert - wla dapat mabago
        Assert.That(result.ReleasedConfirmations, Is.EqualTo(0));
        Assert.That(result.ExpiredRequests, Is.EqualTo(0));
        Assert.That(result.AutoConfirmedDeliveries, Is.EqualTo(0));
        Assert.That(pendingReq.Status, Is.EqualTo(RequestStatus.PendingConfirmation));
        Assert.That(openReq.Status, Is.EqualTo(RequestStatus.Open));
        Assert.That(deliveredReq.Status, Is.EqualTo(RequestStatus.Delivered));
    }

    [Test]
    public async Task RunSweepAsync_PastAllCutoffs_ReleasesConfirmationsExpiresOpenAndAutoConfirmsDelivered()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var communityId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var helperId = Guid.NewGuid();

        // 1) pending confirmation accepted at BaseUtc (sa BaseUtc + 24h, lagpas na sa 5-min window)
        var pendingReq = new ErrandRequest(requesterId, communityId, "Pending", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(48), 50m, createdAtUtc: BaseUtc);
        pendingReq.AcceptByHelper(helperId, BaseUtc);

        // 2) open request na ang deadline ay BaseUtc + 1h
        var overdueReq = new ErrandRequest(requesterId, communityId, "Overdue", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(1), 50m, createdAtUtc: BaseUtc);

        // 3) delivered request at BaseUtc (sa BaseUtc + 24h, sakto na sa 24-hr auto-confirm)
        var deliveredReq = new ErrandRequest(requesterId, communityId, "Delivered", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(48), 50m, createdAtUtc: BaseUtc);
        deliveredReq.AcceptByHelper(helperId, BaseUtc);
        deliveredReq.ConfirmHelper(requesterId, BaseUtc);
        deliveredReq.StartTask(helperId);
        deliveredReq.MarkDelivered(helperId, BaseUtc);

        db.Set<ErrandRequest>().AddRange(pendingReq, overdueReq, deliveredReq);
        await db.SaveChangesAsync();

        // act - advance clock to BaseUtc + 24 hours
        var clock = new FixedTimeProvider(BaseUtc.AddHours(24));
        var processor = CreateProcessor(db, clock);
        var result = await processor.RunSweepAsync();

        // assert - lahat ng 3 timeout rules dapat gumana
        Assert.That(result.ReleasedConfirmations, Is.EqualTo(1));
        Assert.That(result.ExpiredRequests, Is.EqualTo(1));
        Assert.That(result.AutoConfirmedDeliveries, Is.EqualTo(1));

        Assert.That(pendingReq.Status, Is.EqualTo(RequestStatus.Open));
        Assert.That(pendingReq.HelperId, Is.Null);
        Assert.That(overdueReq.Status, Is.EqualTo(RequestStatus.Expired));
        Assert.That(deliveredReq.Status, Is.EqualTo(RequestStatus.AwaitingPayment));
    }
}
