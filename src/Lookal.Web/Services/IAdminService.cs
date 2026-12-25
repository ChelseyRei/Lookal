using Lookal.Web.Models;

namespace Lookal.Web.Services;

// abstraction - interface pra sa admin verification review, report moderation, at direct request removal
public interface IAdminService
{
    Task<IReadOnlyList<VerificationSubmissionDto>> GetPendingVerificationsAsync(
        CancellationToken cancellationToken = default);

    Task<VerificationSubmissionDto?> GetVerificationSubmissionByIdAsync(
        Guid submissionId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<VerificationSubmissionDto>> ApproveVerificationAsync(
        Guid submissionId,
        Guid adminUserId,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<VerificationSubmissionDto>> RejectVerificationAsync(
        Guid submissionId,
        Guid adminUserId,
        string reason,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReportDto>> GetOpenReportsAsync(
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ReportDto>> ModerateReportAsync(
        Guid reportId,
        Guid adminUserId,
        ReportStatus action,
        string? adminNote = null,
        CancellationToken cancellationToken = default);

    Task<ServiceResult<ErrandRequest>> RemoveRequestAsync(
        Guid requestId,
        Guid adminUserId,
        string? reason = null,
        CancellationToken cancellationToken = default);
}
