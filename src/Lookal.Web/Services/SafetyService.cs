using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng isafetyservice - hinahandle ung reporting (user, request, at message; wla duplicate open report) at user blocking/unblocking
public sealed class SafetyService : ISafetyService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;

    public SafetyService(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // magsusubmit ng report sa user, request, o chat message - bawal ang self-report, fake target, at duplicate open report
    public async Task<ServiceResult<ReportDto>> SubmitReportAsync(
        Guid reporterId,
        SubmitReportDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (reporterId == Guid.Empty)
            return ServiceResult<ReportDto>.Fail("AUTH", string.Empty, "Reporter ID is required.");

        if (!Enum.IsDefined(dto.TargetType))
            return ServiceResult<ReportDto>.Fail("INVALID_TARGET", nameof(dto.TargetType), "Invalid report target type.");

        if (dto.TargetId == Guid.Empty)
            return ServiceResult<ReportDto>.Fail("INVALID_TARGET", nameof(dto.TargetId), "Target ID is required.");

        if (string.IsNullOrWhiteSpace(dto.Reason))
            return ServiceResult<ReportDto>.Fail("REASON_REQUIRED", nameof(dto.Reason), "Report reason is required.");

        var targetError = await ValidateReportTargetAsync(reporterId, dto.TargetType, dto.TargetId, cancellationToken);
        if (targetError is not null)
            return ServiceResult<ReportDto>.Fail(targetError.Code, targetError.Field, targetError.Message);

        // check kung may open report na ung parehong reporter pra sa parehong target (asnotracking kasi check lng)
        var duplicateOpen = await _db.Set<Report>()
            .AsNoTracking()
            .AnyAsync(r =>
                r.ReporterId == reporterId &&
                r.TargetType == dto.TargetType &&
                r.TargetId == dto.TargetId &&
                r.Status == ReportStatus.Open,
                cancellationToken);

        if (duplicateOpen)
            return ServiceResult<ReportDto>.Fail("DUPLICATE_REPORT", string.Empty, "You already have an open report for this target.");

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var report = new Report(reporterId, dto.TargetType, dto.TargetId, dto.Reason, dto.Note, utcNow);

        _db.Set<Report>().Add(report);

        var adminIds = await AdminRoleChecker.GetActiveAdminUserIdsAsync(_db, cancellationToken);
        var adminNotice = $"New {dto.TargetType.ToString().ToLowerInvariant()} safety report submitted: {report.Reason}.";
        foreach (var adminId in adminIds)
        {
            _db.Set<Notification>().Add(new Notification(adminId, NotificationType.ReportSubmitted, adminNotice, utcNow));
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return ServiceResult<ReportDto>.Fail("DUPLICATE_REPORT", string.Empty, "You already have an open report for this target.");
        }

        return ServiceResult<ReportDto>.Ok(ToDto(report));
    }

    // magbblock ng user - dadaan sa userblock constructor pra ma-enforce ung bawal self-block at existence check
    public async Task<ServiceResult> BlockUserAsync(
        Guid blockerId,
        Guid blockedId,
        CancellationToken cancellationToken = default)
    {
        if (blockerId == Guid.Empty || blockedId == Guid.Empty)
            return ServiceResult.Fail("INVALID_USER", string.Empty, "Valid user IDs are required.");

        if (blockerId == blockedId)
            return ServiceResult.Fail("SELF_BLOCK", string.Empty, "A user cannot block themselves.");

        var targetExists = await _db.Users
            .AsNoTracking()
            .AnyAsync(u => u.Id == blockedId, cancellationToken);

        if (!targetExists)
            return ServiceResult.Fail("NOT_FOUND", nameof(blockedId), "User to block was not found.");

        var alreadyBlocked = await _db.Set<UserBlock>()
            .AsNoTracking()
            .AnyAsync(b => b.BlockerId == blockerId && b.BlockedId == blockedId, cancellationToken);

        if (alreadyBlocked)
            return ServiceResult.Ok();

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var block = new UserBlock(blockerId, blockedId, utcNow);

        _db.Set<UserBlock>().Add(block);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // idempotent pag dalawang sabay na block request ung pumasok
            return ServiceResult.Ok();
        }

        return ServiceResult.Ok();
    }

    // idempotent unblock - kahit di naman naka-block ung user, ok lng ung balik at wla error
    public async Task<ServiceResult> UnblockUserAsync(
        Guid blockerId,
        Guid blockedId,
        CancellationToken cancellationToken = default)
    {
        var existing = await _db.Set<UserBlock>()
            .FirstOrDefaultAsync(b => b.BlockerId == blockerId && b.BlockedId == blockedId, cancellationToken);

        if (existing is null)
            return ServiceResult.Ok();

        _db.Set<UserBlock>().Remove(existing);
        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult.Ok();
    }

    // listahan ng mga binlock ng user (asnotracking kasi read-only lng)
    public async Task<IReadOnlyList<BlockedUserDto>> GetBlockedUsersAsync(
        Guid blockerId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<UserBlock>()
            .AsNoTracking()
            .Where(b => b.BlockerId == blockerId)
            .OrderByDescending(b => b.CreatedAtUtc)
            .Select(b => new BlockedUserDto(
                b.BlockedId,
                b.Blocked != null ? b.Blocked.FullName : string.Empty,
                b.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    private async Task<TaskValidationError?> ValidateReportTargetAsync(
        Guid reporterId,
        ReportTargetType targetType,
        Guid targetId,
        CancellationToken cancellationToken)
    {
        switch (targetType)
        {
            case ReportTargetType.User:
            {
                if (targetId == reporterId)
                    return new TaskValidationError("SELF_REPORT", nameof(SubmitReportDto.TargetId), "You cannot report yourself.");

                var userExists = await _db.Users
                    .AsNoTracking()
                    .AnyAsync(u => u.Id == targetId, cancellationToken);

                return userExists
                    ? null
                    : new TaskValidationError("NOT_FOUND", nameof(SubmitReportDto.TargetId), "Reported user was not found.");
            }

            case ReportTargetType.Request:
            {
                var request = await _db.Set<ErrandRequest>()
                    .AsNoTracking()
                    .Where(r => r.Id == targetId)
                    .Select(r => new { r.Id, r.RequesterId })
                    .FirstOrDefaultAsync(cancellationToken);

                if (request is null)
                    return new TaskValidationError("NOT_FOUND", nameof(SubmitReportDto.TargetId), "Reported request was not found.");

                if (request.RequesterId == reporterId)
                    return new TaskValidationError("SELF_REPORT", nameof(SubmitReportDto.TargetId), "You cannot report your own request.");

                return null;
            }

            case ReportTargetType.Message:
            {
                var message = await _db.Set<Message>()
                    .AsNoTracking()
                    .Where(m => m.Id == targetId)
                    .Select(m => new { m.Id, m.SenderId, m.RequestId })
                    .FirstOrDefaultAsync(cancellationToken);

                if (message is null)
                    return new TaskValidationError("NOT_FOUND", nameof(SubmitReportDto.TargetId), "Reported message was not found.");

                if (message.SenderId == reporterId)
                    return new TaskValidationError("SELF_REPORT", nameof(SubmitReportDto.TargetId), "You cannot report your own message.");

                var taskParticipants = await _db.Set<ErrandRequest>()
                    .AsNoTracking()
                    .Where(r => r.Id == message.RequestId)
                    .Select(r => new { r.RequesterId, r.HelperId })
                    .FirstOrDefaultAsync(cancellationToken);

                var isParticipant = taskParticipants is not null &&
                    (taskParticipants.RequesterId == reporterId ||
                     (taskParticipants.HelperId.HasValue && taskParticipants.HelperId.Value == reporterId));

                return isParticipant
                    ? null
                    : new TaskValidationError("FORBIDDEN", nameof(SubmitReportDto.TargetId), "Only task participants can report messages in a task chat.");
            }

            default:
                return new TaskValidationError("INVALID_TARGET", nameof(SubmitReportDto.TargetType), "Invalid report target type.");
        }
    }

    private static ReportDto ToDto(Report r) =>
        new(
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
            r.ResolutionNote);
}
