using Lookal.Tests.Helpers;
using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Validation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;

namespace Lookal.Tests.Services;

[TestFixture]
public class RequestServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);

    private sealed class ConcurrencyThrowingDbContext : AppDbContext
    {
        public bool ThrowConcurrencyOnNextSave { get; set; }

        public ConcurrencyThrowingDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (ThrowConcurrencyOnNextSave)
            {
                ThrowConcurrencyOnNextSave = false;
                throw new DbUpdateConcurrencyException("Simulated PostgreSQL xmin conflict.");
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private static RequestService CreateService(AppDbContext db, TimeProvider clock)
    {
        ITaskValidationRule[] rules =
        [
            new DeadlineRule(),
            new MinimumFeeRule(),
            new ProhibitedItemRule()
        ];

        return new RequestService(db, new RequestValidator(rules, clock), clock);
    }

    private static CreateRequestDto CreateValidDto(
        string title = "Grocery pickup",
        string description = "Buy rice and milk from the nearby store",
        RequestCategory category = RequestCategory.Groceries,
        double lat = 14.612345,
        double lng = 120.998765,
        DateTime? deadlineUtc = null,
        decimal fee = 50.00m,
        decimal? itemBudget = 200.00m,
        string? exactAddress = "Unit 7A, 22 Sampaguita St.") =>
        new(
            Title: title,
            Description: description,
            Category: category,
            Lat: lat,
            Lng: lng,
            DeadlineUtc: deadlineUtc ?? BaseUtc.AddHours(2),
            Fee: fee,
            ItemBudget: itemBudget,
            ExactAddress: exactAddress);

    private static ApplicationUser CreateUser(
        string phone,
        string fullName,
        Guid? communityId = null,
        VerificationStatus verificationStatus = VerificationStatus.None,
        AccountStatus status = AccountStatus.Active) =>
        new()
        {
            Id = Guid.NewGuid(),
            UserName = phone,
            PhoneNumber = phone,
            FullName = fullName,
            DateOfBirth = new DateOnly(1995, 5, 10),
            CommunityId = communityId,
            VerificationStatus = verificationStatus,
            Status = status,
            CreatedAt = BaseUtc
        };

    [Test]
    public async Task CreateRequestAsync_WhenSuspendedWithoutCommunityOrInactiveCommunity_ReturnsExpectedError()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var community = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var inactiveComm = new Community("Closed Area", 14.60, 120.99, 2.0, "CLS-01", BaseUtc);
        inactiveComm.Deactivate();

        var suspended = CreateUser("+639171111111", "Suspended User", community.Id, status: AccountStatus.Suspended);
        var noCommunity = CreateUser("+639172222222", "No Community User", communityId: null);
        var inactiveMember = CreateUser("+639173333333", "Inactive Member", inactiveComm.Id);

        db.Set<Community>().AddRange(community, inactiveComm);
        db.Users.AddRange(suspended, noCommunity, inactiveMember);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc));

        // act
        var suspendedRes = await service.CreateRequestAsync(suspended.Id, CreateValidDto());
        var noCommRes = await service.CreateRequestAsync(noCommunity.Id, CreateValidDto());
        var inactiveRes = await service.CreateRequestAsync(inactiveMember.Id, CreateValidDto());

        // assert
        Assert.That(suspendedRes.Succeeded, Is.False);
        Assert.That(suspendedRes.Errors[0].Code, Is.EqualTo("E-501"));
        Assert.That(noCommRes.Succeeded, Is.False);
        Assert.That(noCommRes.Errors[0].Code, Is.EqualTo("COMMUNITY"));
        Assert.That(inactiveRes.Succeeded, Is.False);
        Assert.That(inactiveRes.Errors[0].Code, Is.EqualTo("COMMUNITY_INACTIVE"));
    }

    [Test]
    public async Task CreateRequestAsync_WhenPolymorphicValidationFails_AggregatesE201E202E203()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var community = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171111111", "Ana Requester", community.Id);

        db.Set<Community>().Add(community);
        db.Users.Add(requester);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc));
        var invalidDto = CreateValidDto(
            title: "Buy beer",
            description: "Quick alcohol run",
            deadlineUtc: BaseUtc.AddMinutes(10),
            fee: 10.00m);

        // act
        var result = await service.CreateRequestAsync(requester.Id, invalidDto);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors.Select(e => e.Code), Is.EquivalentTo(new[] { "E-201", "E-202", "E-203" }));
    }

    [Test]
    public async Task UpdateRequestAsync_EnforcesOwnershipOpenStatusAndSuspendedAccountGuard()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var owner = CreateUser("+639171000001", "Owner", comm.Id);
        var other = CreateUser("+639171000002", "Other", comm.Id, VerificationStatus.Verified);
        var suspended = CreateUser("+639171000003", "Suspended", comm.Id, status: AccountStatus.Suspended);

        var openReq = new ErrandRequest(owner.Id, comm.Id, "Original Title", "Original Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        db.Set<Community>().Add(comm);
        db.Users.AddRange(owner, other, suspended);
        db.Set<ErrandRequest>().Add(openReq);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc));

        // act
        var validEdit = await service.UpdateRequestAsync(openReq.Id, owner.Id, CreateValidDto(title: "Updated Title", fee: 75m));
        var otherUserEdit = await service.UpdateRequestAsync(openReq.Id, other.Id, CreateValidDto(title: "Hijack"));
        var suspendedEdit = await service.UpdateRequestAsync(openReq.Id, suspended.Id, CreateValidDto(title: "Blocked"));

        openReq.AcceptByHelper(other.Id, BaseUtc.AddMinutes(5));
        await db.SaveChangesAsync();
        var nonOpenEdit = await service.UpdateRequestAsync(openReq.Id, owner.Id, CreateValidDto(title: "Too Late"));

        // assert
        Assert.That(validEdit.Succeeded, Is.True);
        Assert.That(openReq.Title, Is.EqualTo("Updated Title"));
        Assert.That(openReq.Fee, Is.EqualTo(75m));
        Assert.That(otherUserEdit.Succeeded, Is.False);
        Assert.That(suspendedEdit.Succeeded, Is.False);
        Assert.That(suspendedEdit.Errors[0].Code, Is.EqualTo("E-501"));
        Assert.That(nonOpenEdit.Succeeded, Is.False);
    }

    [Test]
    public async Task GetCommunityFeedAsync_AndAdminAllOpenFeed_SupportSortingIsolationAndBilateralBlocks()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var commA = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var commB = new Community("Kapitolyo", 14.57, 121.06, 2.0, "KAP-01", BaseUtc);

        var viewer = CreateUser("+639171000001", "Viewer", commA.Id);
        var allowedPoster = CreateUser("+639171000002", "Allowed Poster", commA.Id);
        var blockedByViewer = CreateUser("+639171000003", "Blocked By Viewer", commA.Id);
        var blockedViewer = CreateUser("+639171000004", "Blocked Viewer", commA.Id);
        var outsider = CreateUser("+639171000005", "Outsider", commB.Id);

        var visibleMedicine = new ErrandRequest(
            allowedPoster.Id, commA.Id, "Buy medicine", "Maintenance tablets",
            RequestCategory.Medicine, 14.612345, 120.998765, BaseUtc.AddHours(3), 100m,
            exactAddress: "Secret Unit 1", createdAtUtc: BaseUtc.AddMinutes(5));
        var visibleGrocery = new ErrandRequest(
            allowedPoster.Id, commA.Id, "Buy eggs", "One tray",
            RequestCategory.Groceries, 14.615555, 120.991111, BaseUtc.AddHours(2), 50m,
            exactAddress: "Secret Unit 2", createdAtUtc: BaseUtc);
        var expiredReq = new ErrandRequest(
            allowedPoster.Id, commA.Id, "Expired post", "Past deadline",
            RequestCategory.Errands, 14.61, 120.99, BaseUtc.AddMinutes(-5), 50m, createdAtUtc: BaseUtc.AddHours(-2));
        var otherCommunityReq = new ErrandRequest(
            outsider.Id, commB.Id, "Other community", "Not visible to commA",
            RequestCategory.Errands, 14.575, 121.065, BaseUtc.AddHours(4), 120m, createdAtUtc: BaseUtc);
        var blockedByViewerReq = new ErrandRequest(
            blockedByViewer.Id, commA.Id, "Blocked by viewer", "Hidden",
            RequestCategory.Errands, 14.61, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        var blockedViewerReq = new ErrandRequest(
            blockedViewer.Id, commA.Id, "Blocked viewer", "Hidden",
            RequestCategory.Errands, 14.61, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);

        db.Set<Community>().AddRange(commA, commB);
        db.Users.AddRange(viewer, allowedPoster, blockedByViewer, blockedViewer, outsider);
        db.Set<ErrandRequest>().AddRange(
            visibleMedicine, visibleGrocery, expiredReq, otherCommunityReq, blockedByViewerReq, blockedViewerReq);
        db.Set<UserBlock>().AddRange(
            new UserBlock(viewer.Id, blockedByViewer.Id, BaseUtc),
            new UserBlock(blockedViewer.Id, viewer.Id, BaseUtc));
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc));

        // act
        var allFeed = await service.GetCommunityFeedAsync(viewer.Id);
        var feeSortedFeed = await service.GetCommunityFeedAsync(viewer.Id, sortBy: "fee");
        var medFeed = await service.GetCommunityFeedAsync(viewer.Id, RequestCategory.Medicine);
        var adminAllFeed = await service.GetAllOpenRequestsForAdminAsync(sortBy: "fee");

        // assert
        Assert.That(allFeed.Select(r => r.Id), Is.EqualTo(new[] { visibleGrocery.Id, visibleMedicine.Id }));
        Assert.That(feeSortedFeed.Select(r => r.Id), Is.EqualTo(new[] { visibleMedicine.Id, visibleGrocery.Id }));
        Assert.That(medFeed.Select(r => r.Id), Is.EqualTo(new[] { visibleMedicine.Id }));
        Assert.That(adminAllFeed, Has.Count.EqualTo(5));

        foreach (var item in allFeed)
        {
            Assert.That(item.Lat, Is.EqualTo(commA.CenterLat));
            Assert.That(item.Lng, Is.EqualTo(commA.CenterLng));
        }
    }

    [Test]
    public async Task GetRequestByIdAsync_MasksExactLocationBeforeConfirmationAndComputesChatPaymentAnd7DayRatingFlags()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171111111", "Ana Requester", comm.Id);
        var helper = CreateUser("+639172222222", "Ben Helper", comm.Id, VerificationStatus.Verified);
        var bystander = CreateUser("+639173333333", "Carl Bystander", comm.Id);

        const double exactLat = 14.612345;
        const double exactLng = 120.998765;
        const string exactAddress = "Unit 4B, 18 Acacia St.";

        var request = new ErrandRequest(
            requester.Id, comm.Id, "Parcel pickup", "Collect small box",
            RequestCategory.Pickup, exactLat, exactLng, BaseUtc.AddHours(3), 75m,
            exactAddress: exactAddress, createdAtUtc: BaseUtc);

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, helper, bystander);
        db.Set<ErrandRequest>().Add(request);
        await db.SaveChangesAsync();

        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(5));
        var service = CreateService(db, clock);

        // Open: requester sees exact, bystander sees masked community center
        var reqViewOpen = await service.GetRequestByIdAsync(request.Id, requester.Id);
        var bystanderView = await service.GetRequestByIdAsync(request.Id, bystander.Id);
        Assert.That(reqViewOpen!.ExactAddress, Is.EqualTo(exactAddress));
        Assert.That(bystanderView!.ExactAddress, Is.Null);
        Assert.That(bystanderView.Lat, Is.EqualTo(comm.CenterLat));

        // PendingConfirmation: helper still sees masked community center & null ExactAddress
        await service.AcceptRequestAsync(request.Id, helper.Id);
        var helperPending = await service.GetRequestByIdAsync(request.Id, helper.Id);
        Assert.That(helperPending!.ExactAddress, Is.Null);
        Assert.That(helperPending.CanChat, Is.False);

        // Accepted -> Delivered -> Paid: verify CanChat, CanConfirmPayment, and 7-day CanSubmitRating window
        clock.Advance(TimeSpan.FromMinutes(2));
        await service.ConfirmHelperAsync(request.Id, requester.Id);
        var helperAccepted = await service.GetRequestByIdAsync(request.Id, helper.Id);
        Assert.That(helperAccepted!.ExactAddress, Is.EqualTo(exactAddress));
        Assert.That(helperAccepted.CanChat, Is.True);

        await service.StartTaskAsync(request.Id, helper.Id);
        await service.MarkDeliveredAsync(request.Id, helper.Id);
        await service.ConfirmDeliveryAsync(request.Id, requester.Id);

        var txTime = clock.GetUtcNow().UtcDateTime;
        var tx = new Transaction(request.Id, request.Fee, PaymentMethod.Cash, txTime);
        tx.ConfirmByRequester(txTime);
        tx.ConfirmByHelper(txTime);
        request.MarkPaid();
        db.Set<Transaction>().Add(tx);
        await db.SaveChangesAsync();

        var helperPaidWithinWindow = await service.GetRequestByIdAsync(request.Id, helper.Id);
        Assert.That(helperPaidWithinWindow!.CanSubmitRating, Is.True);
        Assert.That(helperPaidWithinWindow.CanChat, Is.True);

        // Advance 8 days past payment: both 24h chat and 7-day rating window must now be closed
        clock.Advance(TimeSpan.FromDays(8));
        var helperAfter8Days = await service.GetRequestByIdAsync(request.Id, helper.Id);
        Assert.That(helperAfter8Days!.CanChat, Is.False);
        Assert.That(helperAfter8Days.CanSubmitRating, Is.False);
    }

    [Test]
    public async Task HelperTasks_KeepsUnratedPaidVisibleWithoutCountingToward3TaskCap_AndPopulatesHistoryTab()
    {
        // arrange - unrated paid task stays visible in MyTasks para makapag-rate, without counting toward e-302 3-task cap
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171111111", "Ana", comm.Id);
        var helper = CreateUser("+639172222222", "Ben", comm.Id, VerificationStatus.Verified);

        ErrandRequest BuildPaidRequest(string title)
        {
            var r = new ErrandRequest(requester.Id, comm.Id, title, "Desc", RequestCategory.Errands, 14.6123, 120.9987, BaseUtc.AddHours(4), 50m, createdAtUtc: BaseUtc);
            r.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(1));
            r.ConfirmHelper(requester.Id, BaseUtc.AddMinutes(2));
            r.StartTask(helper.Id);
            r.MarkDelivered(helper.Id, BaseUtc.AddMinutes(20));
            r.ConfirmDelivery(requester.Id);
            r.MarkPaid();
            return r;
        }

        var paid1 = BuildPaidRequest("Paid 1");
        var paid2 = BuildPaidRequest("Paid 2");
        var paid3 = BuildPaidRequest("Paid 3");
        var cancelledPreConfirm = new ErrandRequest(requester.Id, comm.Id, "Cancelled PreConfirm", "Desc", RequestCategory.Errands, 14.6234, 120.9876, BaseUtc.AddHours(3), 50m, createdAtUtc: BaseUtc);
        cancelledPreConfirm.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(1));
        cancelledPreConfirm.Cancel(helper.Id);

        var newOpenTask = new ErrandRequest(requester.Id, comm.Id, "New Open Task", "Desc", RequestCategory.Errands, 14.61, 120.99, BaseUtc.AddHours(5), 60m, createdAtUtc: BaseUtc);

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, helper);
        db.Set<ErrandRequest>().AddRange(paid1, paid2, paid3, cancelledPreConfirm, newOpenTask);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(30)));

        // act - kahit may 3 unrated Paid tasks si helper, pwede pa rin syang tumanggap ng bagong Open task!
        var activeBeforeRating = await service.GetHelperActiveTasksAsync(helper.Id);
        var acceptNew = await service.AcceptRequestAsync(newOpenTask.Id, helper.Id);

        // once rated by helper, paid1 drops out of active list while staying in history
        db.Set<Rating>().Add(new Rating(paid1.Id, helper.Id, requester.Id, 5, "Great!", BaseUtc.AddMinutes(35)));
        await db.SaveChangesAsync();

        var activeAfterRatingPaid1 = await service.GetHelperActiveTasksAsync(helper.Id);
        var history = await service.GetHelperTaskHistoryAsync(helper.Id);

        // assert
        Assert.That(activeBeforeRating.Select(t => t.Id), Is.EquivalentTo(new[] { paid1.Id, paid2.Id, paid3.Id }));
        Assert.That(acceptNew.Succeeded, Is.True);
        Assert.That(activeAfterRatingPaid1.Select(t => t.Id), Is.EquivalentTo(new[] { paid2.Id, paid3.Id, newOpenTask.Id }));
        Assert.That(history.Select(t => t.Id), Is.EquivalentTo(new[] { paid1.Id, paid2.Id, paid3.Id, cancelledPreConfirm.Id }));

        // cancelled before confirmation keeps coordinates masked in history
        var cancelledDto = history.Single(t => t.Id == cancelledPreConfirm.Id);
        Assert.That(cancelledDto.Lat, Is.EqualTo(comm.CenterLat));
        Assert.That(cancelledDto.Lng, Is.EqualTo(comm.CenterLng));
    }

    [Test]
    public async Task AcceptRequestAsync_RejectsUnverifiedAdminCrossCommunityBlockedAndHandlesConcurrencyConflictWithE303()
    {
        // arrange
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"accept_checks_{Guid.NewGuid():N}")
            .Options;
        await using var db = new ConcurrencyThrowingDbContext(options);

        var commA = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var commB = new Community("Kapitolyo", 14.57, 121.06, 2.0, "KAP-01", BaseUtc);

        var requester = CreateUser("+639171111111", "Ana", commA.Id);
        var unverified = CreateUser("+639172222221", "Unverified", commA.Id, VerificationStatus.Pending);
        var helperOtherComm = CreateUser("+639172222222", "Other Comm", commB.Id, VerificationStatus.Verified);
        var helperBlocked = CreateUser("+639173333333", "Blocked Helper", commA.Id, VerificationStatus.Verified);
        var helperValid = CreateUser("+639174444444", "Valid Helper", commA.Id, VerificationStatus.Verified);
        var adminUser = CreateUser("+639170000001", "Admin", commA.Id, VerificationStatus.Verified);
        var adminRole = new IdentityRole<Guid>(DbInitializer.AdminRoleName)
        {
            Id = Guid.NewGuid(),
            NormalizedName = DbInitializer.AdminRoleName.ToUpperInvariant()
        };

        var openReq = new ErrandRequest(requester.Id, commA.Id, "Open Task", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);

        db.Roles.Add(adminRole);
        db.Set<Community>().AddRange(commA, commB);
        db.Users.AddRange(requester, unverified, helperOtherComm, helperBlocked, helperValid, adminUser);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = adminUser.Id, RoleId = adminRole.Id });
        db.Set<ErrandRequest>().Add(openReq);
        db.Set<UserBlock>().Add(new UserBlock(requester.Id, helperBlocked.Id, BaseUtc));
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(1)));

        // act
        var unverifiedRes = await service.AcceptRequestAsync(openReq.Id, unverified.Id);
        var adminRes = await service.AcceptRequestAsync(openReq.Id, adminUser.Id);
        var crossCommRes = await service.AcceptRequestAsync(openReq.Id, helperOtherComm.Id);
        var blockedRes = await service.AcceptRequestAsync(openReq.Id, helperBlocked.Id);

        db.ThrowConcurrencyOnNextSave = true;
        var concurrencyRes = await service.AcceptRequestAsync(openReq.Id, helperValid.Id);

        // assert
        Assert.That(unverifiedRes.Errors[0].Code, Is.EqualTo("E-301"));
        Assert.That(adminRes.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
        Assert.That(crossCommRes.Errors[0].Code, Is.EqualTo("COMMUNITY"));
        Assert.That(blockedRes.Errors[0].Code, Is.EqualTo("E-303"));
        Assert.That(concurrencyRes.Succeeded, Is.False);
        Assert.That(concurrencyRes.Errors[0].Code, Is.EqualTo("E-303"));
        Assert.That(concurrencyRes.Errors[0].Message, Is.EqualTo(TaskErrorMessages.E303));
    }

    [Test]
    public async Task AcceptRequestAsync_EnforcesMax3ActiveTasksEvenUnderConcurrentParallelCalls()
    {
        // arrange - 5 open tasks sa shared in-memory db, sabay-sabay ia-accept ng iisang helper sa magkakaibang dbcontext instances
        var sharedDbName = $"parallel_cap_{Guid.NewGuid():N}";
        DbContextOptions<AppDbContext> BuildOptions() =>
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(sharedDbName).Options;

        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171111111", "Ana", comm.Id);
        var helper = CreateUser("+639172222222", "Verified Helper", comm.Id, VerificationStatus.Verified);
        var tasks = Enumerable.Range(1, 5)
            .Select(i => new ErrandRequest(requester.Id, comm.Id, $"Task {i}", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc))
            .ToList();

        await using (var seedDb = new TestAppDbContext(BuildOptions()))
        {
            seedDb.Set<Community>().Add(comm);
            seedDb.Users.AddRange(requester, helper);
            seedDb.Set<ErrandRequest>().AddRange(tasks);
            await seedDb.SaveChangesAsync();
        }

        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(1));

        // act - 5 parallel accept calls para sa iisang helper
        var acceptCalls = tasks.Select(async t =>
        {
            await using var isolatedDb = new TestAppDbContext(BuildOptions());
            var svc = CreateService(isolatedDb, clock);
            return await svc.AcceptRequestAsync(t.Id, helper.Id);
        });

        var results = await Task.WhenAll(acceptCalls);

        // assert - eksaktong 3 lng ung dapat pumasok, ung natirang 2 dapat e-302!
        Assert.That(results.Count(r => r.Succeeded), Is.EqualTo(3));
        Assert.That(results.Count(r => !r.Succeeded && r.Errors[0].Code == "E-302"), Is.EqualTo(2));
    }

    [Test]
    public async Task LifecycleTransitionsTimeoutsAndAutoCompletePaid_EmitExpectedNotifications()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171111111", "Ana Requester", comm.Id);
        var helper = CreateUser("+639172222222", "Ben Helper", comm.Id, VerificationStatus.Verified);

        var mainReq = new ErrandRequest(requester.Id, comm.Id, "Main Errand", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(48), 50m, createdAtUtc: BaseUtc);
        var cancelReq = new ErrandRequest(requester.Id, comm.Id, "Cancel Errand", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(48), 50m, createdAtUtc: BaseUtc);
        var expireReq = new ErrandRequest(requester.Id, comm.Id, "Expire Errand", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(1), 50m, createdAtUtc: BaseUtc);
        var autoConfirmReq = new ErrandRequest(requester.Id, comm.Id, "AutoConfirm Errand", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(48), 50m, createdAtUtc: BaseUtc);
        var paidUnratedReq = new ErrandRequest(requester.Id, comm.Id, "Paid Unrated Errand", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(48), 50m, createdAtUtc: BaseUtc);

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, helper);
        db.Set<ErrandRequest>().AddRange(mainReq, cancelReq, expireReq, autoConfirmReq, paidUnratedReq);
        await db.SaveChangesAsync();

        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(1));
        var service = CreateService(db, clock);

        // Accept -> Decline -> Accept -> 5-min Release Timeout
        await service.AcceptRequestAsync(mainReq.Id, helper.Id);
        await service.DeclineHelperAsync(mainReq.Id, requester.Id);
        await service.AcceptRequestAsync(mainReq.Id, helper.Id);
        clock.Advance(TimeSpan.FromMinutes(6));
        await service.ReleaseTimedOutConfirmationsAsync();

        // Accept -> Confirm -> Start -> MarkDelivered -> ConfirmDelivery
        await service.AcceptRequestAsync(mainReq.Id, helper.Id);
        clock.Advance(TimeSpan.FromMinutes(1));
        await service.ConfirmHelperAsync(mainReq.Id, requester.Id);
        await service.StartTaskAsync(mainReq.Id, helper.Id);
        await service.MarkDeliveredAsync(mainReq.Id, helper.Id);
        await service.ConfirmDeliveryAsync(mainReq.Id, requester.Id);

        // Cancel with assigned helper
        await service.AcceptRequestAsync(cancelReq.Id, helper.Id);
        await service.CancelRequestAsync(cancelReq.Id, requester.Id);

        // auto-confirm after 24h, expire overdue, and auto-complete paid past 7-day window
        var now = clock.GetUtcNow().UtcDateTime;
        autoConfirmReq.AcceptByHelper(helper.Id, now);
        autoConfirmReq.ConfirmHelper(requester.Id, now);
        autoConfirmReq.StartTask(helper.Id);
        autoConfirmReq.MarkDelivered(helper.Id, now);

        paidUnratedReq.AcceptByHelper(helper.Id, now);
        paidUnratedReq.ConfirmHelper(requester.Id, now);
        paidUnratedReq.StartTask(helper.Id);
        paidUnratedReq.MarkDelivered(helper.Id, now);
        paidUnratedReq.ConfirmDelivery(requester.Id);
        paidUnratedReq.MarkPaid();
        var tx = new Transaction(paidUnratedReq.Id, paidUnratedReq.Fee, PaymentMethod.Cash, now);
        tx.ConfirmByRequester(now);
        tx.ConfirmByHelper(now);
        db.Set<Transaction>().Add(tx);
        await db.SaveChangesAsync();

        clock.Advance(TimeSpan.FromHours(24));
        await service.ExpireOverdueRequestsAsync();
        await service.AutoConfirmDeliveriesAsync();

        clock.Advance(TimeSpan.FromDays(7));
        var autoCompletedCount = await service.AutoCompletePaidRequestsAsync();

        Assert.That(autoCompletedCount, Is.EqualTo(1));
        Assert.That(paidUnratedReq.Status, Is.EqualTo(RequestStatus.Completed));
        Assert.That(paidUnratedReq.CompletedAtUtc, Is.Not.Null);

        var requesterList = await service.GetRequesterRequestsAsync(requester.Id);
        Assert.That(requesterList, Has.Count.EqualTo(5));
    }

    [Test]
    public async Task GetRequestByIdAsync_DeniesNonMembersAndBlockedUsers_ButAllowsAdmins()
    {
        await using var db = TestAppDbContext.CreateInMemory();
        var commA = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var commB = new Community("Kapitolyo", 14.57, 121.05, 2.0, "KAP-01", BaseUtc);

        var requester = CreateUser("+639171111111", "Ana", commA.Id);
        var sameCommMember = CreateUser("+639172222222", "Ben", commA.Id);
        var otherCommUser = CreateUser("+639173333333", "Carl", commB.Id);
        var blockedByRequester = CreateUser("+639174444444", "Dan", commA.Id);
        var blockerViewer = CreateUser("+639175555555", "Eli", commA.Id);
        var adminUser = CreateUser("+639179999999", "Admin", null);

        var request = new ErrandRequest(
            requester.Id, commA.Id, "Buy bread", "Pandesal from bakery",
            RequestCategory.Groceries, 14.60, 120.99, BaseUtc.AddHours(3), 50m, createdAtUtc: BaseUtc);

        db.Set<Community>().AddRange(commA, commB);
        db.Users.AddRange(requester, sameCommMember, otherCommUser, blockedByRequester, blockerViewer, adminUser);
        db.Set<ErrandRequest>().Add(request);
        db.Set<UserBlock>().AddRange(
            new UserBlock(requester.Id, blockedByRequester.Id, BaseUtc),
            new UserBlock(blockerViewer.Id, requester.Id, BaseUtc));
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(5)));

        // act
        var sameCommView = await service.GetRequestByIdAsync(request.Id, sameCommMember.Id);
        var otherCommView = await service.GetRequestByIdAsync(request.Id, otherCommUser.Id);
        var blockedByReqView = await service.GetRequestByIdAsync(request.Id, blockedByRequester.Id);
        var blockerViewerView = await service.GetRequestByIdAsync(request.Id, blockerViewer.Id);
        var adminView = await service.GetRequestByIdAsync(request.Id, adminUser.Id, isAdmin: true);

        // assert
        Assert.That(sameCommView, Is.Not.Null);
        Assert.That(otherCommView, Is.Null);
        Assert.That(blockedByReqView, Is.Null);
        Assert.That(blockerViewerView, Is.Null);
        Assert.That(adminView, Is.Not.Null);
    }

    [Test]
    public async Task GetCommunityFeedAsync_SortByFee_OrdersByHighestFeeThenSoonestDeadline()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171001001", "Ana", comm.Id);
        var viewer = CreateUser("+639171001002", "Ben", comm.Id);

        var lowFeeSoon = new ErrandRequest(
            requester.Id, comm.Id, "Low fee soon", "Details", RequestCategory.Errands,
            14.60, 120.99, BaseUtc.AddHours(1), 30m, createdAtUtc: BaseUtc);
        var highFeeLater = new ErrandRequest(
            requester.Id, comm.Id, "High fee later", "Details", RequestCategory.Errands,
            14.60, 120.99, BaseUtc.AddHours(4), 100m, createdAtUtc: BaseUtc.AddMinutes(1));
        var highFeeSooner = new ErrandRequest(
            requester.Id, comm.Id, "High fee sooner", "Details", RequestCategory.Errands,
            14.60, 120.99, BaseUtc.AddHours(2), 100m, createdAtUtc: BaseUtc.AddMinutes(2));

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, viewer);
        db.Set<ErrandRequest>().AddRange(lowFeeSoon, highFeeLater, highFeeSooner);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(10)));

        // act
        var feed = await service.GetCommunityFeedAsync(viewer.Id, sortBy: " FEE ");

        // assert
        Assert.That(
            feed.Select(r => r.Title),
            Is.EqualTo(new[] { "High fee sooner", "High fee later", "Low fee soon" }));
    }

    [Test]
    public async Task GetCommunityFeedAsync_SortByNewest_OrdersByMostRecentlyCreatedFirst()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171001003", "Ana", comm.Id);
        var viewer = CreateUser("+639171001004", "Ben", comm.Id);

        var oldest = new ErrandRequest(
            requester.Id, comm.Id, "Oldest", "Details", RequestCategory.Groceries,
            14.60, 120.99, BaseUtc.AddHours(1), 50m, createdAtUtc: BaseUtc);
        var middle = new ErrandRequest(
            requester.Id, comm.Id, "Middle", "Details", RequestCategory.Groceries,
            14.60, 120.99, BaseUtc.AddHours(3), 80m, createdAtUtc: BaseUtc.AddMinutes(5));
        var newest = new ErrandRequest(
            requester.Id, comm.Id, "Newest", "Details", RequestCategory.Groceries,
            14.60, 120.99, BaseUtc.AddHours(2), 40m, createdAtUtc: BaseUtc.AddMinutes(10));

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, viewer);
        db.Set<ErrandRequest>().AddRange(oldest, middle, newest);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(15)));

        // act
        var feed = await service.GetCommunityFeedAsync(viewer.Id, sortBy: "newest");

        // assert
        Assert.That(
            feed.Select(r => r.Title),
            Is.EqualTo(new[] { "Newest", "Middle", "Oldest" }));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("invalid")]
    [TestCase("deadline")]
    public async Task GetCommunityFeedAsync_WhenSortByNullOrInvalid_DefaultsToSoonestDeadline(string? sortBy)
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171001005", "Ana", comm.Id);
        var viewer = CreateUser("+639171001006", "Ben", comm.Id);

        var latestDeadline = new ErrandRequest(
            requester.Id, comm.Id, "Latest", "Details", RequestCategory.Medicine,
            14.60, 120.99, BaseUtc.AddHours(5), 200m, createdAtUtc: BaseUtc.AddMinutes(10));
        var soonestDeadline = new ErrandRequest(
            requester.Id, comm.Id, "Soonest", "Details", RequestCategory.Medicine,
            14.60, 120.99, BaseUtc.AddHours(1), 25m, createdAtUtc: BaseUtc);
        var midDeadline = new ErrandRequest(
            requester.Id, comm.Id, "Mid", "Details", RequestCategory.Medicine,
            14.60, 120.99, BaseUtc.AddHours(3), 100m, createdAtUtc: BaseUtc.AddMinutes(5));

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, viewer);
        db.Set<ErrandRequest>().AddRange(latestDeadline, soonestDeadline, midDeadline);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(15)));

        // act
        var feed = await service.GetCommunityFeedAsync(viewer.Id, sortBy: sortBy);

        // assert
        Assert.That(
            feed.Select(r => r.Title),
            Is.EqualTo(new[] { "Soonest", "Mid", "Latest" }));
    }

    [Test]
    public async Task AcceptRequestAsync_PopulatesNotificationRequestId()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171002001", "Ana", comm.Id);
        var helper = CreateUser("+639171002002", "Ben", comm.Id, VerificationStatus.Verified);

        var request = new ErrandRequest(
            requester.Id, comm.Id, "Pharmacy pickup", "Details", RequestCategory.Medicine,
            14.60, 120.99, BaseUtc.AddHours(3), 50m, createdAtUtc: BaseUtc);

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, helper);
        db.Set<ErrandRequest>().Add(request);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(5)));

        // act
        var result = await service.AcceptRequestAsync(request.Id, helper.Id);
        var notification = db.Set<Notification>().Single(n => n.UserId == requester.Id);

        // assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(notification.Type, Is.EqualTo(NotificationType.HelperOffered));
        Assert.That(notification.RequestId, Is.EqualTo(request.Id));
    }
}
