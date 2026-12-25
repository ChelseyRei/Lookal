namespace Lookal.Web.Services;

// reputation tiers ng user base sa dami ng natapos na tasks at average rating
public enum ReputationTier
{
    Newcomer = 0,
    RisingHelper = 1,
    TrustedNeighbor = 2,
    CommunityChampion = 3
}

// input dto pag magsusubmit ng mutual rating (1-5 stars + optional comment max 300 chars)
public sealed record SubmitRatingDto(
    Guid RequestId,
    int Stars,
    string? Comment = null);

// read-only dto ng naisave na rating
public sealed record RatingDto(
    Guid Id,
    Guid RequestId,
    Guid RaterId,
    Guid RateeId,
    int Stars,
    string? Comment,
    DateTime CreatedAtUtc);

// reputation summary ng user pra sa profile at community feed filtering (kasama fullname at completion rate)
public sealed record UserReputationDto(
    Guid UserId,
    double AverageRating,
    int TotalRatingsReceived,
    int TotalRequestsFiled,
    int TotalTasksCompleted,
    ReputationTier Tier,
    string TrustLabel,
    string FullName = "",
    double CompletionRate = 0.0);
