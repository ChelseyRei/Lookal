using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using Lookal.Web.Services.Validation;
using NUnit.Framework;

namespace Lookal.Tests.Services;

[TestFixture]
public class RequestServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc);

    private static RequestService CreateService(TestAppDbContext db, TimeProvider clock)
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
    public async Task CreateRequestAsync_WhenSuspendedOrWithoutCommunity_ReturnsExpectedError()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var community = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var suspended = CreateUser("+639171111111", "Suspended User", community.Id, status: AccountStatus.Suspended);
        var noCommunity = CreateUser("+639172222222", "No Community User", communityId: null);

        db.Set<Community>().Add(community);
        db.Users.AddRange(suspended, noCommunity);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc));

        // act
        var suspendedRes = await service.CreateRequestAsync(suspended.Id, CreateValidDto());
        var noCommRes = await service.CreateRequestAsync(noCommunity.Id, CreateValidDto());

        // assert
        Assert.That(suspendedRes.Succeeded, Is.False);
        Assert.That(suspendedRes.Errors[0].Code, Is.EqualTo("E-501"));
        Assert.That(noCommRes.Succeeded, Is.False);
        Assert.That(noCommRes.Errors[0].Code, Is.EqualTo("COMMUNITY"));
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
    public async Task GetCommunityFeedAsync_IsolatesCommunityExcludesExpiredAndTwoWayBlocksAndMasksCoordsWithCommunityCenter()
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
            RequestCategory.Medicine, 14.612345, 120.998765, BaseUtc.AddHours(3), 60m,
            exactAddress: "Secret Unit 1", createdAtUtc: BaseUtc);
        var visibleGrocery = new ErrandRequest(
            allowedPoster.Id, commA.Id, "Buy eggs", "One tray",
            RequestCategory.Groceries, 14.615555, 120.991111, BaseUtc.AddHours(2), 50m,
            exactAddress: "Secret Unit 2", createdAtUtc: BaseUtc);
        var expiredReq = new ErrandRequest(
            allowedPoster.Id, commA.Id, "Expired post", "Past deadline",
            RequestCategory.Errands, 14.61, 120.99, BaseUtc.AddMinutes(-5), 50m, createdAtUtc: BaseUtc.AddHours(-2));
        var otherCommunityReq = new ErrandRequest(
            outsider.Id, commB.Id, "Other community", "Not visible",
            RequestCategory.Errands, 14.575, 121.065, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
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
        var medFeed = await service.GetCommunityFeedAsync(viewer.Id, RequestCategory.Medicine);

        // assert
        Assert.That(allFeed.Select(r => r.Id), Is.EqualTo(new[] { visibleGrocery.Id, visibleMedicine.Id }));

        foreach (var item in allFeed)
        {
            Assert.That(item.Lat, Is.EqualTo(commA.CenterLat));
            Assert.That(item.Lng, Is.EqualTo(commA.CenterLng));
        }

        Assert.That(medFeed.Select(r => r.Id), Is.EqualTo(new[] { visibleMedicine.Id }));
    }

    [Test]
    public async Task GetRequestByIdAsync_MasksExactLocationBeforeAcceptanceAndRevealsAfterConfirmationWithFlags()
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
        Assert.That(reqViewOpen.Lat, Is.EqualTo(exactLat));
        Assert.That(reqViewOpen.Lng, Is.EqualTo(exactLng));
        Assert.That(bystanderView!.ExactAddress, Is.Null);
        Assert.That(bystanderView.Lat, Is.EqualTo(comm.CenterLat));
        Assert.That(bystanderView.Lng, Is.EqualTo(comm.CenterLng));

        // PendingConfirmation: helper still sees masked community center & null ExactAddress
        await service.AcceptRequestAsync(request.Id, helper.Id);
        var helperPending = await service.GetRequestByIdAsync(request.Id, helper.Id);
        Assert.That(helperPending!.ExactAddress, Is.Null);
        Assert.That(helperPending.Lat, Is.EqualTo(comm.CenterLat));
        Assert.That(helperPending.Lng, Is.EqualTo(comm.CenterLng));

        // Accepted: helper now sees exact coords & ExactAddress
        clock.Advance(TimeSpan.FromMinutes(2));
        await service.ConfirmHelperAsync(request.Id, requester.Id);
        var helperAccepted = await service.GetRequestByIdAsync(request.Id, helper.Id);
        Assert.That(helperAccepted!.ExactAddress, Is.EqualTo(exactAddress));
        Assert.That(helperAccepted.Lat, Is.EqualTo(exactLat));
        Assert.That(helperAccepted.Lng, Is.EqualTo(exactLng));

        // Payment & rating flags reflected in RequestDetailDto
        var tx = new Transaction(request.Id, request.Fee, PaymentMethod.Cash, BaseUtc.AddMinutes(20));
        tx.ConfirmByRequester(BaseUtc.AddMinutes(20));
        db.Set<Transaction>().Add(tx);
        db.Set<Rating>().Add(new Rating(request.Id, requester.Id, helper.Id, 5, "Great!", BaseUtc.AddMinutes(25)));
        await db.SaveChangesAsync();

        var reqViewFlags = await service.GetRequestByIdAsync(request.Id, requester.Id);
        var helperViewFlags = await service.GetRequestByIdAsync(request.Id, helper.Id);
        Assert.That(reqViewFlags!.RequesterConfirmedPayment, Is.True);
        Assert.That(reqViewFlags.HelperConfirmedPayment, Is.False);
        Assert.That(reqViewFlags.IsPaymentFullyConfirmed, Is.False);
        Assert.That(reqViewFlags.CurrentUserHasRated, Is.True);
        Assert.That(helperViewFlags!.CurrentUserHasRated, Is.False);
    }

    [Test]
    public async Task GetHelperActiveTasksAsync_MasksCoordsWhilePendingConfirmationAndRevealsWhenAccepted()
    {
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171111111", "Ana", comm.Id);
        var helper = CreateUser("+639172222222", "Ben", comm.Id, VerificationStatus.Verified);

        var pending = new ErrandRequest(
            requester.Id, comm.Id, "Pending Task", "Desc",
            RequestCategory.Errands, 14.6123, 120.9987, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        pending.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(1));

        var accepted = new ErrandRequest(
            requester.Id, comm.Id, "Accepted Task", "Desc",
            RequestCategory.Errands, 14.6234, 120.9876, BaseUtc.AddHours(3), 50m, createdAtUtc: BaseUtc);
        accepted.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(1));
        accepted.ConfirmHelper(requester.Id, BaseUtc.AddMinutes(2));

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, helper);
        db.Set<ErrandRequest>().AddRange(pending, accepted);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(5)));

        // act
        var tasks = await service.GetHelperActiveTasksAsync(helper.Id);

        // assert
        var pendingDto = tasks.Single(t => t.Id == pending.Id);
        var acceptedDto = tasks.Single(t => t.Id == accepted.Id);

        Assert.That(pendingDto.Lat, Is.EqualTo(comm.CenterLat));
        Assert.That(pendingDto.Lng, Is.EqualTo(comm.CenterLng));
        Assert.That(acceptedDto.Lat, Is.EqualTo(14.6234));
        Assert.That(acceptedDto.Lng, Is.EqualTo(120.9876));
    }

    [Test]
    public async Task AcceptRequestAsync_WhenHelperIsUnverified_ReturnsE301Error()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171111111", "Ana", comm.Id);
        var unverified = CreateUser("+639172222222", "Unverified Helper", comm.Id, VerificationStatus.Pending);
        var request = new ErrandRequest(
            requester.Id, comm.Id, "Pickup", "Details",
            RequestCategory.Pickup, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, unverified);
        db.Set<ErrandRequest>().Add(request);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc));

        // act
        var result = await service.AcceptRequestAsync(request.Id, unverified.Id);

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("E-301"));
        Assert.That(result.Errors[0].Message, Is.EqualTo(TaskErrorMessages.E301));
    }

    [Test]
    public async Task AcceptRequestAsync_EnforcesMax3ActiveTasksBoundary_ReturnsE302OnFourthTask()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var comm = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var requester = CreateUser("+639171111111", "Ana", comm.Id);
        var helper = CreateUser("+639172222222", "Verified Helper", comm.Id, VerificationStatus.Verified);

        var active1 = new ErrandRequest(requester.Id, comm.Id, "Task 1", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        active1.AcceptByHelper(helper.Id, BaseUtc);
        var active2 = new ErrandRequest(requester.Id, comm.Id, "Task 2", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        active2.AcceptByHelper(helper.Id, BaseUtc);
        var open3 = new ErrandRequest(requester.Id, comm.Id, "Task 3", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        var open4 = new ErrandRequest(requester.Id, comm.Id, "Task 4", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, helper);
        db.Set<ErrandRequest>().AddRange(active1, active2, open3, open4);
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(1)));

        // act
        var thirdResult = await service.AcceptRequestAsync(open3.Id, helper.Id);
        var fourthResult = await service.AcceptRequestAsync(open4.Id, helper.Id);

        // assert
        Assert.That(thirdResult.Succeeded, Is.True);
        Assert.That(fourthResult.Succeeded, Is.False);
        Assert.That(fourthResult.Errors[0].Code, Is.EqualTo("E-302"));
        Assert.That(fourthResult.Errors[0].Message, Is.EqualTo(TaskErrorMessages.E302));
    }

    [Test]
    public async Task AcceptRequestAsync_WhenCrossCommunityOrBlockedOrNotOpen_ReturnsExpectedFailure()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var commA = new Community("Riverside", 14.59, 120.98, 2.5, "RIV-01", BaseUtc);
        var commB = new Community("Kapitolyo", 14.57, 121.06, 2.0, "KAP-01", BaseUtc);

        var requester = CreateUser("+639171111111", "Ana", commA.Id);
        var helperOtherComm = CreateUser("+639172222222", "Other Comm", commB.Id, VerificationStatus.Verified);
        var helperBlocked = CreateUser("+639173333333", "Blocked Helper", commA.Id, VerificationStatus.Verified);
        var helperValid = CreateUser("+639174444444", "Valid Helper", commA.Id, VerificationStatus.Verified);

        var openReq = new ErrandRequest(requester.Id, commA.Id, "Open Task", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        var claimedReq = new ErrandRequest(requester.Id, commA.Id, "Claimed Task", "Desc", RequestCategory.Errands, 14.60, 120.99, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        claimedReq.AcceptByHelper(helperValid.Id, BaseUtc);

        db.Set<Community>().AddRange(commA, commB);
        db.Users.AddRange(requester, helperOtherComm, helperBlocked, helperValid);
        db.Set<ErrandRequest>().AddRange(openReq, claimedReq);
        db.Set<UserBlock>().Add(new UserBlock(requester.Id, helperBlocked.Id, BaseUtc));
        await db.SaveChangesAsync();

        var service = CreateService(db, new FixedTimeProvider(BaseUtc.AddMinutes(1)));

        // act
        var crossComm = await service.AcceptRequestAsync(openReq.Id, helperOtherComm.Id);
        var blocked = await service.AcceptRequestAsync(openReq.Id, helperBlocked.Id);
        var alreadyTaken = await service.AcceptRequestAsync(claimedReq.Id, helperValid.Id);

        // assert
        Assert.That(crossComm.Succeeded, Is.False);
        Assert.That(crossComm.Errors[0].Code, Is.EqualTo("COMMUNITY"));
        Assert.That(blocked.Succeeded, Is.False);
        Assert.That(blocked.Errors[0].Code, Is.EqualTo("E-303"));
        Assert.That(alreadyTaken.Succeeded, Is.False);
        Assert.That(alreadyTaken.Errors[0].Code, Is.EqualTo("E-303"));
    }

    [Test]
    public async Task LifecycleTransitionsAndTimeouts_EmitExpectedInAppNotifications()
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

        db.Set<Community>().Add(comm);
        db.Users.AddRange(requester, helper);
        db.Set<ErrandRequest>().AddRange(mainReq, cancelReq, expireReq, autoConfirmReq);
        await db.SaveChangesAsync();

        var clock = new FixedTimeProvider(BaseUtc.AddMinutes(1));
        var service = CreateService(db, clock);

        // Accept -> Decline
        await service.AcceptRequestAsync(mainReq.Id, helper.Id);
        await service.DeclineHelperAsync(mainReq.Id, requester.Id);

        // Accept -> 5-min Release Timeout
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

        // Auto-confirm after 24h + Expire overdue
        autoConfirmReq.AcceptByHelper(helper.Id, clock.GetUtcNow().UtcDateTime);
        autoConfirmReq.ConfirmHelper(requester.Id, clock.GetUtcNow().UtcDateTime);
        autoConfirmReq.StartTask(helper.Id);
        autoConfirmReq.MarkDelivered(helper.Id, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync();

        clock.Advance(TimeSpan.FromHours(24));
        await service.ExpireOverdueRequestsAsync();
        await service.AutoConfirmDeliveriesAsync();

        var notifications = db.Set<Notification>().ToList();
        Assert.That(notifications.Any(n => n.UserId == requester.Id && n.Type == NotificationType.HelperOffered), Is.True);
        Assert.That(notifications.Count(n => n.UserId == helper.Id && n.Type == NotificationType.HelperDeclined), Is.EqualTo(2));
        Assert.That(notifications.Any(n => n.UserId == helper.Id && n.Type == NotificationType.HelperConfirmed), Is.True);
        Assert.That(notifications.Any(n => n.UserId == requester.Id && n.Type == NotificationType.TaskStarted), Is.True);
        Assert.That(notifications.Any(n => n.UserId == requester.Id && n.Type == NotificationType.TaskDelivered && n.Body.Contains("Main Errand")), Is.True);
        Assert.That(notifications.Any(n => n.UserId == helper.Id && n.Type == NotificationType.TaskDelivered && n.Body.Contains("Main Errand")), Is.True);
        Assert.That(notifications.Any(n => n.UserId == helper.Id && n.Type == NotificationType.TaskCancelled && n.Body.Contains("Cancel Errand")), Is.True);
        Assert.That(notifications.Any(n => n.UserId == requester.Id && n.Type == NotificationType.TaskExpired && n.Body.Contains("Expire Errand")), Is.True);
        Assert.That(notifications.Any(n => n.UserId == requester.Id && n.Type == NotificationType.TaskDelivered && n.Body.Contains("automatically confirmed")), Is.True);
        Assert.That(notifications.Any(n => n.UserId == helper.Id && n.Type == NotificationType.TaskDelivered && n.Body.Contains("automatically confirmed")), Is.True);
    }

    [Test]
    public async Task GetRequestByIdAsync_DeniesNonMembersAndBlockedUsers_ButAllowsAdmins()
    {
        // test ng community at block privacy check sa request details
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
}
