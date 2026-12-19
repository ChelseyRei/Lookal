using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng isafetyservice - hinahandle ung reporting (wla duplicate open report) at user blocking/unblocking
public sealed class SafetyService : ISafetyService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;

    public SafetyService(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // magsusubmit ng report sa user o request - bawal ang duplicate open report mula sa parehong reporter
    public async Task<ServiceResult<ReportDto>> SubmitReportAsync(
        Guid reporterId,
        SubmitReportDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (reporterId == Guid.Empty)
            return ServiceResult<ReportDto>.Fail("AUTH", string.Empty, "Reporter ID is required.");

        if (dto.TargetType is not (ReportTargetType.User or ReportTargetType.Request))
            return ServiceResult<ReportDto>.Fail("INVALID_TARGET", nameof(dto.TargetType), "Reports can only target a User or a Request.");

        if (dto.TargetId == Guid.Empty)
            return ServiceResult<ReportDto>.Fail("INVALID_TARGET", nameof(dto.TargetId), "Target ID is required.");

        if (dto.TargetType == ReportTargetType.User && dto.TargetId == reporterId)
            return ServiceResult<ReportDto>.Fail("SELF_REPORT", nameof(dto.TargetId), "You cannot report yourself.");

        if (string.IsNullOrWhiteSpace(dto.Reason))
            return ServiceResult<ReportDto>.Fail("REASON_REQUIRED", nameof(dto.Reason), "Report reason is required.");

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
        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult<ReportDto>.Ok(ToDto(report));
    }

    // magbblock ng user - dadaan sa userblock constructor pra ma-enforce ung bawal self-block
    public async Task<ServiceResult> BlockUserAsync(
        Guid blockerId,
        Guid blockedId,
        CancellationToken cancellationToken = default)
    {
        if (blockerId == Guid.Empty || blockedId == Guid.Empty)
            return ServiceResult.Fail("INVALID_USER", string.Empty, "Valid user IDs are required.");

        if (blockerId == blockedId)
            return ServiceResult.Fail("SELF_BLOCK", string.Empty, "A user cannot block themselves.");

        var alreadyBlocked = await _db.Set<UserBlock>()
            .AsNoTracking()
            .AnyAsync(b => b.BlockerId == blockerId && b.BlockedId == blockedId, cancellationToken);

        if (alreadyBlocked)
            return ServiceResult.Ok();

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var block = new UserBlock(blockerId, blockedId, utcNow);

        _db.Set<UserBlock>().Add(block);
        await _db.SaveChangesAsync(cancellationToken);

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

    private static ReportDto ToDto(Report r) =>
        new(r.Id, r.ReporterId, r.TargetType, r.TargetId, r.Reason, r.Note, r.Status, r.HandledById, r.CreatedAtUtc, r.ResolvedAtUtc);
}
