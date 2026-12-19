namespace Lookal.Web.Services;

// abstraction - interface pra sa reporting at user blocking, nakatago sa loob ung ef core queries
public interface ISafetyService
{
    Task<ServiceResult<ReportDto>> SubmitReportAsync(
        Guid reporterId,
        SubmitReportDto dto,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> BlockUserAsync(
        Guid blockerId,
        Guid blockedId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult> UnblockUserAsync(
        Guid blockerId,
        Guid blockedId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<BlockedUserDto>> GetBlockedUsersAsync(
        Guid blockerId,
        CancellationToken cancellationToken = default);
}
