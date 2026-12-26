using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng iratingservice - hinahandle ung 1-5 stars validation, 7-day window,
// duplicate rating prevention, auto-complete pag parehong nag-rate, at reputation tier calculation
public sealed class RatingService : IRatingService
{
    public const int MaxCommentLength = 300;

    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;

    public RatingService(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // magsusubmit ng rating - valid lng pag paid/completed ung task, participant ung rater, wla pang duplicate, at within 7 days
    public async Task<ServiceResult<RatingDto>> SubmitRatingAsync(
        Guid raterId,
        SubmitRatingDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.Stars is < 1 or > 5)
            return ServiceResult<RatingDto>.Fail("INVALID_STARS", nameof(dto.Stars), "Rating must be between 1 and 5 stars.");

        if (!string.IsNullOrWhiteSpace(dto.Comment) && dto.Comment.Trim().Length > MaxCommentLength)
            return ServiceResult<RatingDto>.Fail("COMMENT_TOO_LONG", nameof(dto.Comment), $"Comment cannot exceed {MaxCommentLength} characters.");

        var request = await _db.Set<ErrandRequest>()
            .Include(r => r.Transaction)
            .FirstOrDefaultAsync(r => r.Id == dto.RequestId, cancellationToken);

        if (request is null)
            return ServiceResult<RatingDto>.Fail("NOT_FOUND", string.Empty, "Request was not found.");

        if (request.Status is not (RequestStatus.Paid or RequestStatus.Completed))
            return ServiceResult<RatingDto>.Fail("INVALID_STATUS", string.Empty, "Ratings can only be submitted once payment is confirmed.");

        if (request.HelperId is null)
            return ServiceResult<RatingDto>.Fail("INVALID_STATUS", string.Empty, "Cannot rate a task without an assigned helper.");

        // determine kung sino ung ratee (kabilang party) - garantisado ding di pwedeng mag-rate ng sarili
        Guid rateeId;
        if (raterId == request.RequesterId)
            rateeId = request.HelperId.Value;
        else if (raterId == request.HelperId.Value)
            rateeId = request.RequesterId;
        else
            return ServiceResult<RatingDto>.Fail("FORBIDDEN", string.Empty, "Only task participants can submit a rating.");

        // check ung 7-day rating window mula sa completion/payment timestamp (utc)
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var anchorUtc = request.CompletedAtUtc
            ?? request.Transaction?.PaidAtUtc
            ?? request.DeliveredAtUtc
            ?? request.CreatedAtUtc;

        if (utcNow > anchorUtc.Add(Rating.RatingWindow))
            return ServiceResult<RatingDto>.Fail("WINDOW_EXPIRED", string.Empty, "Ratings must be submitted within 7 days of completion.");

        // check kung nakapag-rate na ung user sa task na to (max 1 rating per user per task)
        var alreadyRated = await _db.Set<Rating>()
            .AsNoTracking()
            .AnyAsync(r => r.RequestId == request.Id && r.RaterId == raterId, cancellationToken);

        if (alreadyRated)
            return ServiceResult<RatingDto>.Fail("DUPLICATE_RATING", string.Empty, "You have already rated this task.");

        var rating = new Rating(
            requestId: request.Id,
            raterId: raterId,
            rateeId: rateeId,
            stars: dto.Stars,
            comment: dto.Comment,
            createdAtUtc: utcNow);

        _db.Set<Rating>().Add(rating);

        // pag nag-rate na din ung kabilang party at paid pa ung status, mark na as completed ung task
        var otherPartyAlreadyRated = await _db.Set<Rating>()
            .AsNoTracking()
            .AnyAsync(r => r.RequestId == request.Id && r.RaterId == rateeId, cancellationToken);

        if (otherPartyAlreadyRated && request.Status == RequestStatus.Paid)
        {
            request.Complete(utcNow);
            var body = $"\"{request.Title}\" is now completed! Both ratings have been submitted.";
            _db.Set<Notification>().Add(new Notification(request.RequesterId, NotificationType.TaskCompleted, body, utcNow, request.Id));
            _db.Set<Notification>().Add(new Notification(request.HelperId.Value, NotificationType.TaskCompleted, body, utcNow, request.Id));
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<RatingDto>.Fail(
                "CONCURRENCY",
                string.Empty,
                "Rating submission conflicted with another update. Please try again.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult<RatingDto>.Fail(
                "DUPLICATE_RATING",
                string.Empty,
                "You have already rated this task.");
        }

        return ServiceResult<RatingDto>.Ok(new RatingDto(
            rating.Id,
            rating.RequestId,
            rating.RaterId,
            rating.RateeId,
            rating.Stars,
            rating.Comment,
            rating.CreatedAtUtc));
    }

    // kinocompute ung reputation summary ng user (asnotracking lahat kasi read-only analytics lng)
    public async Task<UserReputationDto> GetUserReputationAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var fullName = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.FullName)
            .FirstOrDefaultAsync(cancellationToken) ?? string.Empty;

        var receivedStars = await _db.Set<Rating>()
            .AsNoTracking()
            .Where(r => r.RateeId == userId)
            .Select(r => r.Stars)
            .ToListAsync(cancellationToken);

        var totalRatings = receivedStars.Count;
        var averageRating = totalRatings > 0
            ? Math.Round(receivedStars.Average(), 2)
            : 0.0;

        var totalRequestsFiled = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .CountAsync(r => r.RequesterId == userId, cancellationToken);

        var totalTasksCompleted = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .CountAsync(
                r => r.HelperId == userId && (r.Status == RequestStatus.Paid || r.Status == RequestStatus.Completed),
                cancellationToken);

        var totalTasksCancelledAsHelper = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .CountAsync(
                r => r.HelperId == userId && r.Status == RequestStatus.Cancelled,
                cancellationToken);

        var totalTerminalHelperTasks = totalTasksCompleted + totalTasksCancelledAsHelper;
        var completionRate = totalTerminalHelperTasks > 0
            ? Math.Round((double)totalTasksCompleted / totalTerminalHelperTasks * 100.0, 1)
            : 0.0;

        var (tier, label) = CalculateTier(totalTasksCompleted, averageRating);

        return new UserReputationDto(
            UserId: userId,
            AverageRating: averageRating,
            TotalRatingsReceived: totalRatings,
            TotalRequestsFiled: totalRequestsFiled,
            TotalTasksCompleted: totalTasksCompleted,
            Tier: tier,
            TrustLabel: label,
            FullName: fullName,
            CompletionRate: completionRate);
    }

    // access-checked reputation lookup pra sa profile/reputation page (404 pag wla ung user, blocked, o out-of-community)
    public async Task<ServiceResult<UserReputationDto>> GetVisibleUserReputationAsync(
        Guid targetUserId,
        Guid viewerUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        var targetUser = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == targetUserId)
            .Select(u => new { u.Id, u.CommunityId })
            .FirstOrDefaultAsync(cancellationToken);

        if (targetUser is null)
            return ServiceResult<UserReputationDto>.Fail("NOT_FOUND", string.Empty, "User profile was not found.");

        if (!isAdmin && targetUserId != viewerUserId)
        {
            var viewer = await _db.Users
                .AsNoTracking()
                .Where(u => u.Id == viewerUserId)
                .Select(u => new { u.Id, u.CommunityId, u.Status })
                .FirstOrDefaultAsync(cancellationToken);

            if (viewer is null || viewer.Status == AccountStatus.Suspended)
                return ServiceResult<UserReputationDto>.Fail("FORBIDDEN", string.Empty, "Access denied.");

            var isBlocked = await _db.Set<UserBlock>()
                .AsNoTracking()
                .AnyAsync(b =>
                    (b.BlockerId == viewerUserId && b.BlockedId == targetUserId) ||
                    (b.BlockerId == targetUserId && b.BlockedId == viewerUserId),
                    cancellationToken);

            if (isBlocked)
                return ServiceResult<UserReputationDto>.Fail("NOT_FOUND", string.Empty, "User profile was not found.");

            var sameCommunity = viewer.CommunityId.HasValue
                && targetUser.CommunityId.HasValue
                && viewer.CommunityId.Value == targetUser.CommunityId.Value;

            if (!sameCommunity)
            {
                var sharedTask = await _db.Set<ErrandRequest>()
                    .AsNoTracking()
                    .AnyAsync(r =>
                        (r.RequesterId == viewerUserId && r.HelperId == targetUserId) ||
                        (r.RequesterId == targetUserId && r.HelperId == viewerUserId),
                        cancellationToken);

                if (!sharedTask)
                {
                    return ServiceResult<UserReputationDto>.Fail(
                        "FORBIDDEN",
                        string.Empty,
                        "You can only view reputation profiles within your community or shared tasks.");
                }
            }
        }

        var reputation = await GetUserReputationAsync(targetUserId, cancellationToken);
        return ServiceResult<UserReputationDto>.Ok(reputation);
    }

    // pure helper pra sa reputation tier calculation - madali ding i-unit test ung exact thresholds
    public static (ReputationTier Tier, string TrustLabel) CalculateTier(int totalTasksCompleted, double averageRating)
    {
        if (totalTasksCompleted >= 20 && averageRating >= 4.7)
            return (ReputationTier.CommunityChampion, "Community Champion");

        if (totalTasksCompleted >= 10 && averageRating >= 4.5)
            return (ReputationTier.TrustedNeighbor, "Trusted Neighbor");

        if (totalTasksCompleted >= 3 && averageRating >= 4.0)
            return (ReputationTier.RisingHelper, "Rising Helper");

        return (ReputationTier.Newcomer, "Newcomer");
    }
}
