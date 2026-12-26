namespace Lookal.Web.Services;

// abstraction - interface pra sa pag-submit ng mutual ratings at pag-compute ng user reputation tier
public interface IRatingService
{
    Task<ServiceResult<RatingDto>> SubmitRatingAsync(
        Guid raterId,
        SubmitRatingDto dto,
        CancellationToken cancellationToken = default);

    Task<UserReputationDto> GetUserReputationAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<UserReputationDto>> GetVisibleUserReputationAsync(
        Guid targetUserId,
        Guid viewerUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);
}
