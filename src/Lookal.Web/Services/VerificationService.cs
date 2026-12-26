using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng iverificationservice - nagvvalidate ng e-401 (jpg/png + magic bytes + <= 5 mb),
// nagsasave sa private storage via ifilestorageservice, at nag-uupdate ng user verificationstatus to pending
public sealed class VerificationService : IVerificationService
{
    public const int MaxFileSizeBytes = 5 * 1024 * 1024; // 5 mb

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly AppDbContext _db;
    private readonly IFileStorageService _storage;
    private readonly TimeProvider _timeProvider;

    public VerificationService(
        AppDbContext db,
        IFileStorageService storage,
        TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // validate id photo at selfie (e-401), block duplicate pending submissions, save privately, at notify admins
    public async Task<ServiceResult<VerificationSubmissionDto>> SubmitVerificationAsync(
        Guid userId,
        SubmitVerificationDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
            return ServiceResult<VerificationSubmissionDto>.Fail("AUTH", string.Empty, "User account was not found.");

        if (user.Status == AccountStatus.Suspended)
            return ServiceResult<VerificationSubmissionDto>.Fail("E-501", string.Empty, TaskErrorMessages.E501);

        if (user.VerificationStatus == VerificationStatus.Verified)
            return ServiceResult<VerificationSubmissionDto>.Fail("ALREADY_VERIFIED", string.Empty, "Your account is already verified.");

        var hasPendingSubmission = user.VerificationStatus == VerificationStatus.Pending ||
            await _db.Set<VerificationSubmission>()
                .AsNoTracking()
                .AnyAsync(v => v.UserId == userId && v.Status == VerificationStatus.Pending, cancellationToken);

        if (hasPendingSubmission)
        {
            return ServiceResult<VerificationSubmissionDto>.Fail(
                "ALREADY_PENDING",
                string.Empty,
                "You already have a verification submission pending admin review.");
        }

        // check pareho ung id photo at selfie laban sa e-401 (extension, magic bytes, at 5 mb max)
        var idExt = ValidateImageFile(dto.IdPhoto);
        if (idExt is null)
            return ServiceResult<VerificationSubmissionDto>.Fail("E-401", nameof(dto.IdPhoto), TaskErrorMessages.E401);

        var selfieExt = ValidateImageFile(dto.Selfie);
        if (selfieExt is null)
            return ServiceResult<VerificationSubmissionDto>.Fail("E-401", nameof(dto.Selfie), TaskErrorMessages.E401);

        string? idPath = null;
        string? selfiePath = null;

        try
        {
            idPath = await _storage.SavePrivateFileAsync("verifications", idExt, dto.IdPhoto.Content, cancellationToken);
            selfiePath = await _storage.SavePrivateFileAsync("verifications", selfieExt, dto.Selfie.Content, cancellationToken);

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var submission = new VerificationSubmission(user.Id, idPath, selfiePath, utcNow);

            _db.Set<VerificationSubmission>().Add(submission);
            user.VerificationStatus = VerificationStatus.Pending;

            var adminIds = await AdminRoleChecker.GetActiveAdminUserIdsAsync(_db, cancellationToken);
            var adminNotice = $"New ID verification submitted by {user.FullName}.";
            foreach (var adminId in adminIds)
            {
                _db.Set<Notification>().Add(new Notification(adminId, NotificationType.VerificationSubmitted, adminNotice, utcNow));
            }

            await _db.SaveChangesAsync(cancellationToken);

            return ServiceResult<VerificationSubmissionDto>.Ok(new VerificationSubmissionDto(
                submission.Id,
                submission.UserId,
                user.FullName,
                submission.IdPhotoPath,
                submission.SelfiePath,
                submission.Status,
                submission.ReviewedById,
                submission.ReviewedAtUtc,
                submission.RejectionReason,
                submission.CreatedAtUtc));
        }
        catch
        {
            if (idPath is not null)
                await SafeDeleteAsync(idPath);
            if (selfiePath is not null)
                await SafeDeleteAsync(selfiePath);

            throw;
        }
    }

    // e-401 validation - parehong extension at magic-byte header ung chinecheck pra di malusutan ng fake renamed files
    public static string? ValidateImageFile(UploadedFileDto? file)
    {
        if (file is null || string.IsNullOrWhiteSpace(file.FileName) || file.Content is null || file.Content.Length == 0)
            return null;

        if (file.Content.Length > MaxFileSizeBytes)
            return null;

        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        var bytes = file.Content;

        if (ext is ".jpg" or ".jpeg")
        {
            var isJpeg = bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
            return isJpeg ? ".jpg" : null;
        }

        if (ext == ".png")
        {
            var isPng = bytes.Length >= PngSignature.Length && bytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature);
            return isPng ? ".png" : null;
        }

        return null;
    }

    private async Task SafeDeleteAsync(string relativePath)
    {
        try
        {
            await _storage.DeletePrivateFileAsync(relativePath, CancellationToken.None);
        }
        catch
        {
            // best-effort cleanup pra ung original db/storage exception ung umangat
        }
    }
}
