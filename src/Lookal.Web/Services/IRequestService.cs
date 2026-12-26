using Lookal.Web.Models;

namespace Lookal.Web.Services;

// abstraction + isp - focused lng to sa errand request operations imbes na isang malaking god-interface
public interface IRequestService
{
    Task<ServiceResult<ErrandRequest>> CreateRequestAsync(
        Guid requesterId,
        CreateRequestDto dto,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> UpdateRequestAsync(
        Guid requestId,
        Guid actorUserId,
        CreateRequestDto dto,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RequestSummaryDto>> GetCommunityFeedAsync(
        Guid viewerUserId,
        RequestCategory? category = null,
        string? sortBy = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RequestSummaryDto>> GetAllOpenRequestsForAdminAsync(
        RequestCategory? category = null,
        string? sortBy = null,
        CancellationToken cancellationToken = default);

    Task<RequestDetailDto?> GetRequestByIdAsync(
        Guid requestId,
        Guid viewerUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default);

    Task<VerificationStatus> GetUserVerificationStatusAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RequestSummaryDto>> GetRequesterRequestsAsync(
        Guid requesterId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RequestSummaryDto>> GetHelperActiveTasksAsync(
        Guid helperId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RequestSummaryDto>> GetHelperTaskHistoryAsync(
        Guid helperId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> AcceptRequestAsync(
        Guid requestId,
        Guid helperId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> ConfirmHelperAsync(
        Guid requestId,
        Guid requesterId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> DeclineHelperAsync(
        Guid requestId,
        Guid requesterId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> StartTaskAsync(
        Guid requestId,
        Guid helperId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> MarkDeliveredAsync(
        Guid requestId,
        Guid helperId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> ConfirmDeliveryAsync(
        Guid requestId,
        Guid requesterId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> CancelRequestAsync(
        Guid requestId,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<int> ExpireOverdueRequestsAsync(CancellationToken cancellationToken = default);

    Task<int> ReleaseTimedOutConfirmationsAsync(CancellationToken cancellationToken = default);

    Task<int> AutoConfirmDeliveriesAsync(CancellationToken cancellationToken = default);

    Task<int> AutoCompletePaidRequestsAsync(CancellationToken cancellationToken = default);
}
