using Lookal.Web.Models;

namespace Lookal.Web.Services;

// input dto ng uploaded file (filename + raw bytes pra di naka-couple sa http iformfile at madaling ma-unit test)
public sealed record UploadedFileDto(
    string FileName,
    byte[] Content);

// input dto ng id + selfie submission ng helper
public sealed record SubmitVerificationDto(
    UploadedFileDto IdPhoto,
    UploadedFileDto Selfie);

// read-only dto ng verification submission pra sa user at admin review queue
public sealed record VerificationSubmissionDto(
    Guid Id,
    Guid UserId,
    string UserFullName,
    string IdPhotoPath,
    string SelfiePath,
    VerificationStatus Status,
    Guid? ReviewedById,
    DateTime? ReviewedAtUtc,
    string? RejectionReason,
    DateTime CreatedAtUtc);
