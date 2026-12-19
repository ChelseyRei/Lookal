namespace Lookal.Web.Services;

// abstraction - interface pra sa helper id + selfie verification submission
public interface IVerificationService
{
    Task<ServiceResult<VerificationSubmissionDto>> SubmitVerificationAsync(
        Guid userId,
        SubmitVerificationDto dto,
        CancellationToken cancellationToken = default);
}
