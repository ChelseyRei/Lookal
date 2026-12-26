using Lookal.Tests.Helpers;
using Lookal.Web.Models;
using Lookal.Web.Services;
using NUnit.Framework;

namespace Lookal.Tests.Services;

// nunit tests pra sa ratingservice (star boundaries, 7-day vs 8-day window, duplicate check, completion rate, visibility scoping, at reputation tiers)
[TestFixture]
public class RatingServiceTests
{
    private static readonly DateTime BaseUtc = new(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc);

    private static async Task<(Guid RequesterId, Guid HelperId, ErrandRequest Request)> SeedPaidRequestAsync(
        TestAppDbContext db,
        Guid? existingRequesterId = null,
        Guid? existingHelperId = null)
    {
        var community = new Community("San Juan", 14.60, 121.03, 2.0, $"SJ-{Guid.NewGuid():N}"[..8], BaseUtc);
        var requesterId = existingRequesterId ?? Guid.NewGuid();
        var helperId = existingHelperId ?? Guid.NewGuid();

        var request = new ErrandRequest(
            requesterId, community.Id, "Parcel pickup", "Collect small parcel",
            RequestCategory.Pickup, 14.60, 121.03, BaseUtc.AddHours(2), 60.00m, createdAtUtc: BaseUtc);

        request.AcceptByHelper(helperId, BaseUtc.AddMinutes(5));
        request.ConfirmHelper(requesterId, BaseUtc.AddMinutes(7));
        request.StartTask(helperId);
        request.MarkDelivered(helperId, BaseUtc.AddMinutes(30));
        request.ConfirmDelivery(requesterId);
        request.MarkPaid();

        var tx = new Transaction(request.Id, request.Fee, PaymentMethod.Cash, BaseUtc.AddMinutes(35));
        tx.ConfirmByRequester(BaseUtc.AddMinutes(35));
        tx.ConfirmByHelper(BaseUtc.AddMinutes(36));

        db.Set<Community>().Add(community);
        db.Set<ErrandRequest>().Add(request);
        db.Set<Transaction>().Add(tx);
        await db.SaveChangesAsync();

        return (requesterId, helperId, request);
    }

    [TestCase(0)]
    [TestCase(6)]
    public async Task SubmitRatingAsync_WhenStarsOutOfBounds_ReturnsInvalidStarsError(int invalidStars)
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (requesterId, _, request) = await SeedPaidRequestAsync(db);
        var service = new RatingService(db, new FixedTimeProvider(BaseUtc.AddHours(1)));

        // act
        var result = await service.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, invalidStars, "Test"));

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("INVALID_STARS"));
    }

    [TestCase(1)]
    [TestCase(5)]
    public async Task SubmitRatingAsync_WhenStarsAtValidBoundaries_Succeeds(int validStars)
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (requesterId, helperId, request) = await SeedPaidRequestAsync(db);
        var service = new RatingService(db, new FixedTimeProvider(BaseUtc.AddHours(1)));

        // act
        var result = await service.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, validStars, "Good helper"));

        // assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Value!.Stars, Is.EqualTo(validStars));
        Assert.That(result.Value.RateeId, Is.EqualTo(helperId));
    }

    [Test]
    public async Task SubmitRatingAsync_OnExactlyDay7_IsAllowed()
    {
        // arrange - paid at BaseUtc + 36 mins, mag-rate sa eksaktong ika-7 araw
        await using var db = TestAppDbContext.CreateInMemory();
        var (requesterId, _, request) = await SeedPaidRequestAsync(db);
        var exactlyDay7 = BaseUtc.AddMinutes(36).AddDays(7);
        var service = new RatingService(db, new FixedTimeProvider(exactlyDay7));

        // act
        var result = await service.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, 5, "Salamat!"));

        // assert
        Assert.That(result.Succeeded, Is.True);
    }

    [Test]
    public async Task SubmitRatingAsync_OnDay8_ReturnsWindowExpiredError()
    {
        // arrange - lagpas na sa 7-day window (day 8)
        await using var db = TestAppDbContext.CreateInMemory();
        var (requesterId, _, request) = await SeedPaidRequestAsync(db);
        var day8 = BaseUtc.AddMinutes(36).AddDays(8);
        var service = new RatingService(db, new FixedTimeProvider(day8));

        // act
        var result = await service.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, 5, "Too late"));

        // assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Errors[0].Code, Is.EqualTo("WINDOW_EXPIRED"));
    }

    [Test]
    public async Task SubmitRatingAsync_WhenSameUserRatesTwiceOrOutsiderOrTooLongComment_ReturnsExpectedError()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (requesterId, _, request) = await SeedPaidRequestAsync(db);
        var service = new RatingService(db, new FixedTimeProvider(BaseUtc.AddHours(1)));
        await service.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, 5));

        // act
        var duplicate = await service.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, 4));
        var outsider = await service.SubmitRatingAsync(Guid.NewGuid(), new SubmitRatingDto(request.Id, 5));
        var tooLong = await service.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, 5, new string('a', RatingService.MaxCommentLength + 1)));

        // assert
        Assert.That(duplicate.Succeeded, Is.False);
        Assert.That(duplicate.Errors[0].Code, Is.EqualTo("DUPLICATE_RATING"));
        Assert.That(outsider.Succeeded, Is.False);
        Assert.That(outsider.Errors[0].Code, Is.EqualTo("FORBIDDEN"));
        Assert.That(tooLong.Succeeded, Is.False);
        Assert.That(tooLong.Errors[0].Code, Is.EqualTo("COMMENT_TOO_LONG"));
    }

    [Test]
    public async Task SubmitRatingAsync_WhenBothParticipantsRate_TransitionsRequestToCompleted()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var (requesterId, helperId, request) = await SeedPaidRequestAsync(db);
        var service = new RatingService(db, new FixedTimeProvider(BaseUtc.AddHours(1)));

        // act - parehong nag-rate si requester at helper
        await service.SubmitRatingAsync(requesterId, new SubmitRatingDto(request.Id, 5, "Very fast"));
        await service.SubmitRatingAsync(helperId, new SubmitRatingDto(request.Id, 5, "Kind requester"));

        // assert
        Assert.That(request.Status, Is.EqualTo(RequestStatus.Completed));
    }

    [TestCase(0, 0.0, ReputationTier.Newcomer, "Newcomer")]
    [TestCase(2, 5.0, ReputationTier.Newcomer, "Newcomer")]
    [TestCase(3, 4.0, ReputationTier.RisingHelper, "Rising Helper")]
    [TestCase(10, 4.5, ReputationTier.TrustedNeighbor, "Trusted Neighbor")]
    [TestCase(20, 4.7, ReputationTier.CommunityChampion, "Community Champion")]
    public void CalculateTier_MapsTaskCountAndAverageRatingToExpectedTier(
        int completedTasks,
        double avgRating,
        ReputationTier expectedTier,
        string expectedLabel)
    {
        // act
        var (tier, label) = RatingService.CalculateTier(completedTasks, avgRating);

        // assert
        Assert.That(tier, Is.EqualTo(expectedTier));
        Assert.That(label, Is.EqualTo(expectedLabel));
    }

    [Test]
    public async Task GetUserReputationAsync_ComputesAverageRatingCountsCompletionRateAndTierFromDatabase()
    {
        // arrange - 3 natapos na tasks at 1 cancelled task ni helper (completion rate = 75.0%)
        await using var db = TestAppDbContext.CreateInMemory();
        var helper = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "+639171234567",
            PhoneNumber = "+639171234567",
            FullName = "Ben Helper",
            DateOfBirth = new DateOnly(1995, 1, 1)
        };
        db.Users.Add(helper);
        await db.SaveChangesAsync();

        var service = new RatingService(db, new FixedTimeProvider(BaseUtc.AddHours(1)));

        var (req1, _, task1) = await SeedPaidRequestAsync(db, existingHelperId: helper.Id);
        var (req2, _, task2) = await SeedPaidRequestAsync(db, existingHelperId: helper.Id);
        var (req3, _, task3) = await SeedPaidRequestAsync(db, existingHelperId: helper.Id);

        var cancelled = new ErrandRequest(
            req1, Guid.NewGuid(), "Cancelled task", "Details",
            RequestCategory.Errands, 14.60, 121.03, BaseUtc.AddHours(2), 50m, createdAtUtc: BaseUtc);
        cancelled.AcceptByHelper(helper.Id, BaseUtc.AddMinutes(1));
        cancelled.Cancel(helper.Id);
        db.Set<ErrandRequest>().Add(cancelled);
        await db.SaveChangesAsync();

        await service.SubmitRatingAsync(req1, new SubmitRatingDto(task1.Id, 5));
        await service.SubmitRatingAsync(req2, new SubmitRatingDto(task2.Id, 4));
        await service.SubmitRatingAsync(req3, new SubmitRatingDto(task3.Id, 5));

        // act
        var rep = await service.GetUserReputationAsync(helper.Id);

        // assert
        Assert.That(rep.FullName, Is.EqualTo("Ben Helper"));
        Assert.That(rep.TotalTasksCompleted, Is.EqualTo(3));
        Assert.That(rep.CompletionRate, Is.EqualTo(75.0));
        Assert.That(rep.TotalRatingsReceived, Is.EqualTo(3));
        Assert.That(rep.AverageRating, Is.EqualTo(4.67));
        Assert.That(rep.Tier, Is.EqualTo(ReputationTier.RisingHelper));
        Assert.That(rep.TrustLabel, Is.EqualTo("Rising Helper"));
    }

    [Test]
    public async Task GetVisibleUserReputationAsync_EnforcesExistenceBlockAndCommunityBoundaries()
    {
        // arrange
        await using var db = TestAppDbContext.CreateInMemory();
        var commA = Guid.NewGuid();
        var commB = Guid.NewGuid();

        var userA = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171000001", PhoneNumber = "+639171000001", FullName = "Ana", CommunityId = commA, DateOfBirth = new DateOnly(1995, 1, 1) };
        var neighborA = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171000002", PhoneNumber = "+639171000002", FullName = "Ben", CommunityId = commA, DateOfBirth = new DateOnly(1995, 1, 1) };
        var blockedA = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171000003", PhoneNumber = "+639171000003", FullName = "Carl", CommunityId = commA, DateOfBirth = new DateOnly(1995, 1, 1) };
        var outsiderB = new ApplicationUser { Id = Guid.NewGuid(), UserName = "+639171000004", PhoneNumber = "+639171000004", FullName = "Dan", CommunityId = commB, DateOfBirth = new DateOnly(1995, 1, 1) };

        db.Users.AddRange(userA, neighborA, blockedA, outsiderB);
        db.Set<UserBlock>().Add(new UserBlock(userA.Id, blockedA.Id, BaseUtc));
        await db.SaveChangesAsync();

        var service = new RatingService(db, new FixedTimeProvider(BaseUtc));

        // act
        var missingRes = await service.GetVisibleUserReputationAsync(Guid.NewGuid(), userA.Id);
        var sameCommRes = await service.GetVisibleUserReputationAsync(neighborA.Id, userA.Id);
        var blockedRes = await service.GetVisibleUserReputationAsync(blockedA.Id, userA.Id);
        var crossCommRes = await service.GetVisibleUserReputationAsync(outsiderB.Id, userA.Id);
        var adminCrossCommRes = await service.GetVisibleUserReputationAsync(outsiderB.Id, userA.Id, isAdmin: true);

        // assert
        Assert.That(missingRes.Succeeded, Is.False);
        Assert.That(sameCommRes.Succeeded, Is.True);
        Assert.That(blockedRes.Succeeded, Is.False);
        Assert.That(crossCommRes.Succeeded, Is.False);
        Assert.That(adminCrossCommRes.Succeeded, Is.True);
    }
}
