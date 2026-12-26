using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services.Moderation;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng iadminservice - hinahandle ung id verification approval/rejection, polymorphic report moderation, at direct request removal
public sealed class AdminService : IAdminService
{
    private readonly AppDbContext _db;
    private readonly IReadOnlyDictionary<ReportStatus, IModerationActionHandler> _handlers;
    private readonly TimeProvider _timeProvider;

    public AdminService(
        AppDbContext db,
        IEnumerable<IModerationActionHandler> moderationHandlers,
        TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        ArgumentNullException.ThrowIfNull(moderationHandlers);

        // polymorphism + ocp - runtime dictionary dispatch base sa action, wla giant if/else o switch
        _handlers = moderationHandlers.ToDictionary(h => h.Action);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // kinukuha lahat ng pending id verification submissions (asnotracking kasi read-only queue lng)
    public async Task<IReadOnlyList<VerificationSubmissionDto>> GetPendingVerificationsAsync(
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<VerificationSubmission>()
            .AsNoTracking()
            .Where(v => v.Status == VerificationStatus.Pending)
            .OrderBy(v => v.CreatedAtUtc)
            .Select(v => new VerificationSubmissionDto(
                v.Id,
                v.UserId,
                v.User != null ? v.User.FullName : string.Empty,
                v.IdPhotoPath,
                v.SelfiePath,
                v.Status,
                v.ReviewedById,
                v.ReviewedAtUtc,
                v.RejectionReason,
                v.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    // kinukuha ung isang verification submission by id pra sa admin-only private file preview
    public async Task<VerificationSubmissionDto?> GetVerificationSubmissionByIdAsync(
        Guid submissionId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<VerificationSubmission>()
            .AsNoTracking()
            .Where(v => v.Id == submissionId)
            .Select(v => new VerificationSubmissionDto(
                v.Id,
                v.UserId,
                v.User != null ? v.User.FullName : string.Empty,
                v.IdPhotoPath,
                v.SelfiePath,
                v.Status,
                v.ReviewedById,
                v.ReviewedAtUtc,
                v.RejectionReason,
                v.CreatedAtUtc))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // approve id verification - may service-level admin check, iuupdate pareho ung submission at user.verificationstatus + notification
    public async Task<ServiceResult<VerificationSubmissionDto>> ApproveVerificationAsync(
        Guid submissionId,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        if (!await AdminRoleChecker.IsAdminAsync(_db, adminUserId, cancellationToken))
        {
            return ServiceResult<VerificationSubmissionDto>.Fail(
                "FORBIDDEN",
                string.Empty,
                "Administrator privileges are required.");
        }

        var submission = await _db.Set<VerificationSubmission>()
            .Include(v => v.User)
            .FirstOrDefaultAsync(v => v.Id == submissionId, cancellationToken);

        if (submission is null)
            return ServiceResult<VerificationSubmissionDto>.Fail("NOT_FOUND", string.Empty, "Verification submission was not found.");

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            submission.Approve(adminUserId, utcNow);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return ServiceResult<VerificationSubmissionDto>.Fail("INVALID_STATE", string.Empty, ex.Message);
        }

        if (submission.User is not null)
            submission.User.VerificationStatus = VerificationStatus.Verified;

        // kung may lumang duplicate pending submissions ung user, isara na rin pra di aksidenteng ma-reject later
        var otherPending = await _db.Set<VerificationSubmission>()
            .Where(v => v.UserId == submission.UserId && v.Id != submission.Id && v.Status == VerificationStatus.Pending)
            .ToListAsync(cancellationToken);

        foreach (var duplicate in otherPending)
            duplicate.Approve(adminUserId, utcNow);

        _db.Set<Notification>().Add(new Notification(
            submission.UserId,
            NotificationType.VerificationUpdated,
            "Your ID has been verified! You can now accept requests in your community.",
            utcNow));

        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult<VerificationSubmissionDto>.Ok(ToSubmissionDto(submission));
    }

    // reject id verification - di dinodowngrade ung user kung verified na sya mula sa naunang approved submission
    public async Task<ServiceResult<VerificationSubmissionDto>> RejectVerificationAsync(
        Guid submissionId,
        Guid adminUserId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (!await AdminRoleChecker.IsAdminAsync(_db, adminUserId, cancellationToken))
        {
            return ServiceResult<VerificationSubmissionDto>.Fail(
                "FORBIDDEN",
                string.Empty,
                "Administrator privileges are required.");
        }

        var submission = await _db.Set<VerificationSubmission>()
            .Include(v => v.User)
            .FirstOrDefaultAsync(v => v.Id == submissionId, cancellationToken);

        if (submission is null)
            return ServiceResult<VerificationSubmissionDto>.Fail("NOT_FOUND", string.Empty, "Verification submission was not found.");

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            submission.Reject(adminUserId, reason, utcNow);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return ServiceResult<VerificationSubmissionDto>.Fail("INVALID_STATE", string.Empty, ex.Message);
        }

        if (submission.User is not null && submission.User.VerificationStatus != VerificationStatus.Verified)
        {
            submission.User.VerificationStatus = VerificationStatus.Rejected;

            _db.Set<Notification>().Add(new Notification(
                submission.UserId,
                NotificationType.VerificationUpdated,
                $"Your ID verification was rejected: {submission.RejectionReason}",
                utcNow));
        }

        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult<VerificationSubmissionDto>.Ok(ToSubmissionDto(submission));
    }

    // kinukuha lahat ng open reports sa moderation queue (asnotracking pra mabilis)
    public async Task<IReadOnlyList<ReportDto>> GetOpenReportsAsync(
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<Report>()
            .AsNoTracking()
            .Where(r => r.Status == ReportStatus.Open)
            .OrderBy(r => r.CreatedAtUtc)
            .Select(r => new ReportDto(
                r.Id,
                r.ReporterId,
                r.TargetType,
                r.TargetId,
                r.Reason,
                r.Note,
                r.Status,
                r.HandledById,
                r.CreatedAtUtc,
                r.ResolvedAtUtc,
                r.ResolutionNote))
            .ToListAsync(cancellationToken);
    }

    // moderation entry point - may service-level admin check + polymorphic dispatch (dismiss/warn/suspend/remove)
    public async Task<ServiceResult<ReportDto>> ModerateReportAsync(
        Guid reportId,
        Guid adminUserId,
        ReportStatus action,
        string? adminNote = null,
        CancellationToken cancellationToken = default)
    {
        if (!await AdminRoleChecker.IsAdminAsync(_db, adminUserId, cancellationToken))
        {
            return ServiceResult<ReportDto>.Fail(
                "FORBIDDEN",
                string.Empty,
                "Administrator privileges are required.");
        }

        if (!_handlers.TryGetValue(action, out var handler))
            return ServiceResult<ReportDto>.Fail("UNSUPPORTED_ACTION", nameof(action), $"Unsupported moderation action: {action}.");

        var report = await _db.Set<Report>()
            .FirstOrDefaultAsync(r => r.Id == reportId, cancellationToken);

        if (report is null)
            return ServiceResult<ReportDto>.Fail("NOT_FOUND", string.Empty, "Report was not found.");

        if (report.Status != ReportStatus.Open)
            return ServiceResult<ReportDto>.Fail("ALREADY_RESOLVED", string.Empty, "This report has already been resolved.");

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var result = await handler.ExecuteAsync(report, adminUserId, adminNote, utcNow, cancellationToken);

        if (!result.Succeeded)
            return ServiceResult<ReportDto>.Fail(result.Errors);

        _db.Set<Notification>().Add(new Notification(
            report.ReporterId,
            NotificationType.ReportResolved,
            $"Your report has been reviewed and resolved ({report.Status}).",
            utcNow));

        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult<ReportDto>.Ok(new ReportDto(
            report.Id,
            report.ReporterId,
            report.TargetType,
            report.TargetId,
            report.Reason,
            report.Note,
            report.Status,
            report.HandledById,
            report.CreatedAtUtc,
            report.ResolvedAtUtc,
            report.ResolutionNote));
    }

    // direct admin removal ng kahit anong active/open request (access control matrix: remove any request)
    public async Task<ServiceResult<ErrandRequest>> RemoveRequestAsync(
        Guid requestId,
        Guid adminUserId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        if (!await AdminRoleChecker.IsAdminAsync(_db, adminUserId, cancellationToken))
        {
            return ServiceResult<ErrandRequest>.Fail(
                "FORBIDDEN",
                string.Empty,
                "Administrator privileges are required.");
        }

        var request = await _db.Set<ErrandRequest>()
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (request is null)
            return ServiceResult<ErrandRequest>.Fail("NOT_FOUND", string.Empty, "Request was not found.");

        try
        {
            request.RemoveByAdmin();
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<ErrandRequest>.Fail("INVALID_STATUS", string.Empty, ex.Message);
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var requesterBody = string.IsNullOrWhiteSpace(reason)
            ? $"Your request \"{request.Title}\" was removed by an administrator."
            : $"Your request \"{request.Title}\" was removed by an administrator: {reason.Trim()}";

        _db.Set<Notification>().Add(new Notification(request.RequesterId, NotificationType.TaskCancelled, requesterBody, utcNow));

        if (request.HelperId.HasValue)
        {
            _db.Set<Notification>().Add(new Notification(
                request.HelperId.Value,
                NotificationType.TaskCancelled,
                $"Task \"{request.Title}\" was removed by an administrator.",
                utcNow));
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<ErrandRequest>.Fail("CONCURRENCY", string.Empty, TaskErrorMessages.E303);
        }

        return ServiceResult<ErrandRequest>.Ok(request);
    }

    private static VerificationSubmissionDto ToSubmissionDto(VerificationSubmission v) =>
        new(
            v.Id,
            v.UserId,
            v.User?.FullName ?? string.Empty,
            v.IdPhotoPath,
            v.SelfiePath,
            v.Status,
            v.ReviewedById,
            v.ReviewedAtUtc,
            v.RejectionReason,
            v.CreatedAtUtc);
}
