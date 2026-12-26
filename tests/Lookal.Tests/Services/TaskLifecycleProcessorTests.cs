using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Validation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa tasklifecycleprocessor (lahat ng 4 timeout rules + boundary checks) at tasklifecyclebackgroundservice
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

    private sealed class CountingProcessor : ITaskLifecycleProcessor
    {
        public int Calls { get; private set; }
        public bool ThrowOnFirstCall { get; init; }

        public Task<TaskSweepResult> RunSweepAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            if (ThrowOnFirstCall && Calls == 1)
                throw new InvalidOperationException("Simulated transient sweep failure.");

            return Task.FromResult(new TaskSweepResult(1, 0, 0, 0));
        }
    }

    [Test]
    public async Task RunSweepAsync_JustBeforeEachCutoff_DoesNotModifyAnyRequest()
    {
        // arrange - lahat ng 4 requests ay bago pa ung cutoff nila (boundary check)
        await using var db = TestAppDbContext.CreateInMemory();
        var communityId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var helperId = Guid.NewGuid();

        var pendingReq = new ErrandRequest(requesterId, communityId, "Pending", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(30), 50m, createdAtUtc: BaseUtc);
        pendingReq.AcceptByHelper(helperId, BaseUtc);

        var openReq = new ErrandRequest(requesterId, communityId, "Open", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddMinutes(5), 50m, createdAtUtc: BaseUtc);

        var deliveredReq = new ErrandRequest(requesterId, communityId, "Delivered", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(30), 50m, createdAtUtc: BaseUtc);
        deliveredReq.AcceptByHelper(helperId, BaseUtc);
        deliveredReq.ConfirmHelper(requesterId, BaseUtc);
        deliveredReq.StartTask(helperId);
        deliveredReq.MarkDelivered(helperId, BaseUtc);

        var paidReq = new ErrandRequest(requesterId, communityId, "Paid", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(30), 50m, createdAtUtc: BaseUtc);
        paidReq.AcceptByHelper(helperId, BaseUtc);
        paidReq.ConfirmHelper(requesterId, BaseUtc);
        paidReq.StartTask(helperId);
        paidReq.MarkDelivered(helperId, BaseUtc);
        paidReq.ConfirmDelivery(requesterId);
        paidReq.MarkPaid();

        db.Set<ErrandRequest>().AddRange(pendingReq, openReq, deliveredReq, paidReq);
        await db.SaveChangesAsync();

        // act - patakbuhin sa BaseUtc + 4m59s
        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(4).AddSeconds(59));
        var processor = CreateProcessor(db, clock);
        var result = await processor.RunSweepAsync();

        // assert - wla dapat mabago
        Assert.That(result.ReleasedConfirmations, Is.EqualTo(0));
        Assert.That(result.ExpiredRequests, Is.EqualTo(0));
        Assert.That(result.AutoConfirmedDeliveries, Is.EqualTo(0));
        Assert.That(result.AutoCompletedPaidTasks, Is.EqualTo(0));
        Assert.That(pendingReq.Status, Is.EqualTo(RequestStatus.PendingConfirmation));
        Assert.That(openReq.Status, Is.EqualTo(RequestStatus.Open));
        Assert.That(deliveredReq.Status, Is.EqualTo(RequestStatus.Delivered));
        Assert.That(paidReq.Status, Is.EqualTo(RequestStatus.Paid));
    }

    [Test]
    public async Task RunSweepAsync_PastAllCutoffs_ReleasesExpiresAutoConfirmsAndAutoCompletesPaid()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var communityId = Guid.NewGuid();
        var requesterId = Guid.NewGuid();
        var helperId = Guid.NewGuid();

        var pendingReq = new ErrandRequest(requesterId, communityId, "Pending", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddDays(10), 50m, createdAtUtc: BaseUtc);
        pendingReq.AcceptByHelper(helperId, BaseUtc);

        var overdueReq = new ErrandRequest(requesterId, communityId, "Overdue", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddHours(1), 50m, createdAtUtc: BaseUtc);

        var deliveredReq = new ErrandRequest(requesterId, communityId, "Delivered", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddDays(10), 50m, createdAtUtc: BaseUtc);
        deliveredReq.AcceptByHelper(helperId, BaseUtc);
        deliveredReq.ConfirmHelper(requesterId, BaseUtc);
        deliveredReq.StartTask(helperId);
        deliveredReq.MarkDelivered(helperId, BaseUtc);

        var paidReq = new ErrandRequest(requesterId, communityId, "Paid", "Desc", RequestCategory.Errands, 14.6, 121.0, BaseUtc.AddDays(10), 50m, createdAtUtc: BaseUtc);
        paidReq.AcceptByHelper(helperId, BaseUtc);
        paidReq.ConfirmHelper(requesterId, BaseUtc);
        paidReq.StartTask(helperId);
        paidReq.MarkDelivered(helperId, BaseUtc);
        paidReq.ConfirmDelivery(requesterId);
        paidReq.MarkPaid();

        db.Set<ErrandRequest>().AddRange(pendingReq, overdueReq, deliveredReq, paidReq);
        await db.SaveChangesAsync();

        // act - advance clock past 7 days + 1 second so all 4 cutoffs trigger
        var clock = new FixedTimeProvider(BaseUtc.AddDays(7).AddSeconds(1));
        var processor = CreateProcessor(db, clock);
        var result = await processor.RunSweepAsync();

        // assert - lahat ng 4 timeout rules dapat gumana
        Assert.That(result.ReleasedConfirmations, Is.EqualTo(1));
        Assert.That(result.ExpiredRequests, Is.EqualTo(1));
        Assert.That(result.AutoConfirmedDeliveries, Is.EqualTo(1));
        Assert.That(result.AutoCompletedPaidTasks, Is.EqualTo(1));

        Assert.That(pendingReq.Status, Is.EqualTo(RequestStatus.Open));
        Assert.That(pendingReq.HelperId, Is.Null);
        Assert.That(overdueReq.Status, Is.EqualTo(RequestStatus.Expired));
        Assert.That(deliveredReq.Status, Is.EqualTo(RequestStatus.AwaitingPayment));
        Assert.That(paidReq.Status, Is.EqualTo(RequestStatus.Completed));
    }

    [Test]
    public async Task TaskLifecycleBackgroundService_SurvivesTransientProcessorExceptionAndContinuesSweeping()
    {
        // arrange
        var fakeProcessor = new CountingProcessor { ThrowOnFirstCall = true };
        var services = new ServiceCollection();
        services.AddSingleton<ITaskLifecycleProcessor>(fakeProcessor);
        await using var provider = services.BuildServiceProvider();

        var worker = new TaskLifecycleBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<TaskLifecycleBackgroundService>.Instance,
            TimeSpan.FromMilliseconds(15));

        using var cts = new CancellationTokenSource();

        // act
        await worker.StartAsync(cts.Token);
        await Task.Delay(80);
        cts.Cancel();
        await worker.StopAsync(CancellationToken.None);

        // assert - kahit nag-throw ung unang tick, tumuloy pa din sa susunod na ticks
        Assert.That(fakeProcessor.Calls, Is.GreaterThanOrEqualTo(2));
    }
}
