using Lookal.Web.Models;

namespace Lookal.Web.Services;

// abstraction - interface lng ung makikita ng controller, nakatago sa loob ung ef core logic ng communities
public interface ICommunityService
{
    Task<ServiceResult<Community>> CreateCommunityAsync(
        CreateCommunityDto dto,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CommunitySummaryDto>> GetActiveCommunitiesAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CommunitySummaryDto>> GetAllCommunitiesForAdminAsync(
        CancellationToken cancellationToken = default);

    Task<CommunitySummaryDto?> GetByIdAsync(
        Guid communityId,
        CancellationToken cancellationToken = default);

    Task<CommunitySummaryDto?> FindByInviteCodeAsync(
        string inviteCode,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<CommunitySummaryDto>> JoinCommunityAsync(
        Guid userId,
        string inviteCode,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<CommunitySummaryDto>> JoinCommunityByIdAsync(
        Guid userId,
        Guid communityId,
        CancellationToken cancellationToken = default);

    Task<CommunitySummaryDto?> GetUserCurrentCommunityAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<Community>> UpdateCommunityAsync(
        Guid communityId,
        UpdateCommunityDto dto,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> DeactivateCommunityAsync(
        Guid communityId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> ActivateCommunityAsync(
        Guid communityId,
        CancellationToken cancellationToken = default);
}
