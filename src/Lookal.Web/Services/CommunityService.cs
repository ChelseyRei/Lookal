using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng icommunityservice - dto ung create, lookup, join, at admin update/deactivate ng communities
public sealed class CommunityService : ICommunityService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;

    public CommunityService(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // gagawa ng bagong community: check muna ung radius, unique name, at unique invite code
    public async Task<ServiceResult<Community>> CreateCommunityAsync(
        CreateCommunityDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (string.IsNullOrWhiteSpace(dto.Name))
            return ServiceResult<Community>.Fail("COMMUNITY_NAME", nameof(dto.Name), "Community name is required.");

        if (string.IsNullOrWhiteSpace(dto.InviteCode))
            return ServiceResult<Community>.Fail("INVITE_CODE", nameof(dto.InviteCode), "Invite code is required.");

        if (dto.RadiusKm <= 0)
            return ServiceResult<Community>.Fail("RADIUS", nameof(dto.RadiusKm), "Community radius must be greater than zero.");

        var normalizedName = dto.Name.Trim();
        var normalizedNameLower = normalizedName.ToLowerInvariant();
        var normalizedCode = dto.InviteCode.Trim().ToUpperInvariant();

        // asnotracking pra mas mabilis ung duplicate check kasi read-only lng
        var nameExists = await _db.Set<Community>()
            .AsNoTracking()
            .AnyAsync(c => c.Name.ToLower() == normalizedNameLower, cancellationToken);

        if (nameExists)
            return ServiceResult<Community>.Fail("DUPLICATE_NAME", nameof(dto.Name), "A community with this name already exists.");

        var codeExists = await _db.Set<Community>()
            .AsNoTracking()
            .AnyAsync(c => c.InviteCode == normalizedCode, cancellationToken);

        if (codeExists)
            return ServiceResult<Community>.Fail("DUPLICATE_CODE", nameof(dto.InviteCode), "This invite code is already in use.");

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        Community community;
        try
        {
            // encapsulation - ung entity constructor mismo magvvalidate ng lat, lng, at radius
            community = new Community(
                name: normalizedName,
                centerLat: dto.CenterLat,
                centerLng: dto.CenterLng,
                radiusKm: dto.RadiusKm,
                inviteCode: normalizedCode,
                createdAtUtc: utcNow);
        }
        catch (ArgumentException ex)
        {
            return ServiceResult<Community>.Fail("VALIDATION", ex.ParamName ?? string.Empty, ex.Message);
        }

        _db.Set<Community>().Add(community);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            // salo ng concurrent unique-constraint error sa name o invitecode
            return MapUniqueConstraintError(ex);
        }

        return ServiceResult<Community>.Ok(community);
    }

    // kinukuha lahat ng active communities, naka asnotracking kasi read-only lng
    public async Task<IReadOnlyList<CommunitySummaryDto>> GetActiveCommunitiesAsync(
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<Community>()
            .AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name)
            .Select(c => ToSummary(c))
            .ToListAsync(cancellationToken);
    }

    // kinukuha lahat ng communities (active at inactive) pra sa admin management screen
    public async Task<IReadOnlyList<CommunitySummaryDto>> GetAllCommunitiesForAdminAsync(
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<Community>()
            .AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => ToSummary(c))
            .ToListAsync(cancellationToken);
    }

    // hanap ng community by id pra sa admin edit form
    public async Task<CommunitySummaryDto?> GetByIdAsync(
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<Community>()
            .AsNoTracking()
            .Where(c => c.Id == communityId)
            .Select(c => ToSummary(c))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // hanap ng community gamit ung invite code (case-insensitive kasi naka uppercase sa db)
    public async Task<CommunitySummaryDto?> FindByInviteCodeAsync(
        string inviteCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(inviteCode))
            return null;

        var normalizedCode = inviteCode.Trim().ToUpperInvariant();

        return await _db.Set<Community>()
            .AsNoTracking()
            .Where(c => c.InviteCode == normalizedCode)
            .Select(c => ToSummary(c))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // sasali ung user sa community gamit ung invite code - dapat existing at active ung community
    public async Task<ServiceResult<CommunitySummaryDto>> JoinCommunityAsync(
        Guid userId,
        string inviteCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(inviteCode))
            return ServiceResult<CommunitySummaryDto>.Fail("INVITE_CODE", nameof(inviteCode), "Invite code is required.");

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
            return ServiceResult<CommunitySummaryDto>.Fail("AUTH", string.Empty, "User account was not found.");

        if (user.Status == AccountStatus.Suspended)
            return ServiceResult<CommunitySummaryDto>.Fail("E-501", string.Empty, TaskErrorMessages.E501);

        var normalizedCode = inviteCode.Trim().ToUpperInvariant();

        var community = await _db.Set<Community>()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.InviteCode == normalizedCode, cancellationToken);

        if (community is null)
            return ServiceResult<CommunitySummaryDto>.Fail("NOT_FOUND", nameof(inviteCode), "Invalid community invite code.");

        if (!community.IsActive)
            return ServiceResult<CommunitySummaryDto>.Fail("INACTIVE", nameof(inviteCode), "This community is no longer active.");

        user.CommunityId = community.Id;
        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult<CommunitySummaryDto>.Ok(ToSummary(community));
    }

    // sasali o lilipat ung user sa piniling community mula sa listahan (may guards sa missing/suspended/admin/inactive)
    public async Task<ServiceResult<CommunitySummaryDto>> JoinCommunityByIdAsync(
        Guid userId,
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
            return ServiceResult<CommunitySummaryDto>.Fail("AUTH", string.Empty, "User account was not found.");

        if (user.Status == AccountStatus.Suspended)
            return ServiceResult<CommunitySummaryDto>.Fail("E-501", string.Empty, TaskErrorMessages.E501);

        var adminRoleNormalized = DbInitializer.AdminRoleName.ToUpperInvariant();
        var isAdmin = await (
            from ur in _db.UserRoles.AsNoTracking()
            join r in _db.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == userId &&
                  (r.NormalizedName == adminRoleNormalized || r.Name == DbInitializer.AdminRoleName)
            select ur.UserId
        ).AnyAsync(cancellationToken);

        if (isAdmin)
            return ServiceResult<CommunitySummaryDto>.Fail("FORBIDDEN", string.Empty, "Admins manage communities instead of joining one.");

        if (communityId == Guid.Empty)
            return ServiceResult<CommunitySummaryDto>.Fail("NOT_FOUND", nameof(communityId), "Selected community was not found.");

        var community = await _db.Set<Community>()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == communityId, cancellationToken);

        if (community is null)
            return ServiceResult<CommunitySummaryDto>.Fail("NOT_FOUND", nameof(communityId), "Selected community was not found.");

        if (!community.IsActive)
            return ServiceResult<CommunitySummaryDto>.Fail("INACTIVE", nameof(communityId), "This community is no longer active.");

        user.CommunityId = community.Id;
        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult<CommunitySummaryDto>.Ok(ToSummary(community));
    }

    // read-only lookup ng kasalukuyang community ng user (asnotracking kasi display lng)
    public async Task<CommunitySummaryDto?> GetUserCurrentCommunityAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var communityId = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.CommunityId)
            .FirstOrDefaultAsync(cancellationToken);

        if (communityId is null)
            return null;

        return await _db.Set<Community>()
            .AsNoTracking()
            .Where(c => c.Id == communityId.Value)
            .Select(c => ToSummary(c))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // admin update ng community details - may unique check pa din pra di magkabanggaan sa ibang community
    public async Task<ServiceResult<Community>> UpdateCommunityAsync(
        Guid communityId,
        UpdateCommunityDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var community = await _db.Set<Community>()
            .FirstOrDefaultAsync(c => c.Id == communityId, cancellationToken);

        if (community is null)
            return ServiceResult<Community>.Fail("NOT_FOUND", string.Empty, "Community was not found.");

        if (string.IsNullOrWhiteSpace(dto.Name))
            return ServiceResult<Community>.Fail("COMMUNITY_NAME", nameof(dto.Name), "Community name is required.");

        if (string.IsNullOrWhiteSpace(dto.InviteCode))
            return ServiceResult<Community>.Fail("INVITE_CODE", nameof(dto.InviteCode), "Invite code is required.");

        if (dto.RadiusKm <= 0)
            return ServiceResult<Community>.Fail("RADIUS", nameof(dto.RadiusKm), "Community radius must be greater than zero.");

        var normalizedName = dto.Name.Trim();
        var normalizedNameLower = normalizedName.ToLowerInvariant();
        var normalizedCode = dto.InviteCode.Trim().ToUpperInvariant();

        var nameTaken = await _db.Set<Community>()
            .AsNoTracking()
            .AnyAsync(c => c.Id != communityId && c.Name.ToLower() == normalizedNameLower, cancellationToken);

        if (nameTaken)
            return ServiceResult<Community>.Fail("DUPLICATE_NAME", nameof(dto.Name), "A community with this name already exists.");

        var codeTaken = await _db.Set<Community>()
            .AsNoTracking()
            .AnyAsync(c => c.Id != communityId && c.InviteCode == normalizedCode, cancellationToken);

        if (codeTaken)
            return ServiceResult<Community>.Fail("DUPLICATE_CODE", nameof(dto.InviteCode), "This invite code is already in use.");

        try
        {
            // encapsulation - dadaan sa domain methods ng community pra validated lahat ng changes
            community.UpdateDetails(normalizedName, dto.CenterLat, dto.CenterLng, dto.RadiusKm);
            community.SetInviteCode(normalizedCode);
        }
        catch (ArgumentException ex)
        {
            return ServiceResult<Community>.Fail("VALIDATION", ex.ParamName ?? string.Empty, ex.Message);
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            return MapUniqueConstraintError(ex);
        }

        return ServiceResult<Community>.Ok(community);
    }

    // tinutukoy kung invite code o community name ung nag-conflict sa unique index ng db
    private static ServiceResult<Community> MapUniqueConstraintError(DbUpdateException ex)
    {
        var details = ex.InnerException?.Message ?? ex.Message;

        if (details.Contains("IX_Communities_InviteCode", StringComparison.OrdinalIgnoreCase) ||
            details.Contains("InviteCode", StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<Community>.Fail("DUPLICATE_CODE", nameof(CreateCommunityDto.InviteCode), "This invite code is already in use.");
        }

        if (details.Contains("IX_Communities_Name", StringComparison.OrdinalIgnoreCase) ||
            details.Contains("Name", StringComparison.OrdinalIgnoreCase))
        {
            return ServiceResult<Community>.Fail("DUPLICATE_NAME", nameof(CreateCommunityDto.Name), "A community with this name already exists.");
        }

        return ServiceResult<Community>.Fail("DUPLICATE", string.Empty, "Community name or invite code is already in use.");
    }

    // admin deactivate - ginagamit ung encapsulated deactivate() method ng entity
    public async Task<ServiceResult> DeactivateCommunityAsync(
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        var community = await _db.Set<Community>()
            .FirstOrDefaultAsync(c => c.Id == communityId, cancellationToken);

        if (community is null)
            return ServiceResult.Fail("NOT_FOUND", string.Empty, "Community was not found.");

        community.Deactivate();
        await _db.SaveChangesAsync(cancellationToken);
        return ServiceResult.Ok();
    }

    // admin reactivate - ginagamit ung encapsulated activate() method ng entity
    public async Task<ServiceResult> ActivateCommunityAsync(
        Guid communityId,
        CancellationToken cancellationToken = default)
    {
        var community = await _db.Set<Community>()
            .FirstOrDefaultAsync(c => c.Id == communityId, cancellationToken);

        if (community is null)
            return ServiceResult.Fail("NOT_FOUND", string.Empty, "Community was not found.");

        community.Activate();
        await _db.SaveChangesAsync(cancellationToken);
        return ServiceResult.Ok();
    }

    private static CommunitySummaryDto ToSummary(Community c) =>
        new(c.Id, c.Name, c.CenterLat, c.CenterLng, c.RadiusKm, c.InviteCode, c.IsActive, c.CreatedAtUtc);
}
