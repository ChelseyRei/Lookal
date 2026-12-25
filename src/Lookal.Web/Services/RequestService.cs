using Lookal.Web.Data;
using Lookal.Web.Models;
using Lookal.Web.Services.Validation;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng irequestservice - dto ung core business logic ng errands, feed queries, at concurrency handling
public sealed class RequestService : IRequestService
{
    public const int MaxActiveHelperTasks = 3;

    private static readonly RequestStatus[] ActiveHelperStatuses =
    [
        RequestStatus.PendingConfirmation,
        RequestStatus.Accepted,
        RequestStatus.InProgress,
        RequestStatus.Delivered,
        RequestStatus.AwaitingPayment
    ];

    private readonly AppDbContext _db;
    private readonly IRequestValidator _validator;
    private readonly TimeProvider _timeProvider;

    public RequestService(
        AppDbContext db,
        IRequestValidator validator,
        TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _validator = validator ?? throw new ArgumentNullException(nameof(validator));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // gagawa ng bagong request: check muna kung active ung user, may community na, tapos tatakbo ung polymorphic validator
    public async Task<ServiceResult<ErrandRequest>> CreateRequestAsync(
        Guid requesterId,
        CreateRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var requester = await _db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == requesterId, cancellationToken);

        if (requester is null)
            return ServiceResult<ErrandRequest>.Fail("AUTH", string.Empty, "Requester account was not found.");

        if (requester.Status == AccountStatus.Suspended)
            return ServiceResult<ErrandRequest>.Fail("E-501", string.Empty, TaskErrorMessages.E501);

        if (requester.CommunityId is null)
            return ServiceResult<ErrandRequest>.Fail("COMMUNITY", string.Empty, "Join a community before posting a request.");

        var validationErrors = _validator.Validate(dto);
        if (validationErrors.Count > 0)
            return ServiceResult<ErrandRequest>.Fail(validationErrors);

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        ErrandRequest request;
        try
        {
            request = new ErrandRequest(
                requesterId: requester.Id,
                communityId: requester.CommunityId.Value,
                title: dto.Title,
                description: dto.Description,
                category: dto.Category,
                lat: dto.Lat,
                lng: dto.Lng,
                deadlineUtc: dto.DeadlineUtc,
                fee: dto.Fee,
                itemBudget: dto.ItemBudget,
                exactAddress: dto.ExactAddress,
                createdAtUtc: utcNow);
        }
        catch (ArgumentException ex)
        {
            return ServiceResult<ErrandRequest>.Fail("VALIDATION", ex.ParamName ?? string.Empty, ex.Message);
        }

        _db.Set<ErrandRequest>().Add(request);
        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult<ErrandRequest>.Ok(request);
    }

    // pag-edit ng open request ng requester - dumadaan pa din sa polymorphic validator at updatedetails() ng entity
    public async Task<ServiceResult<ErrandRequest>> UpdateRequestAsync(
        Guid requestId,
        Guid actorUserId,
        CreateRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var validationErrors = _validator.Validate(dto);
        if (validationErrors.Count > 0)
            return ServiceResult<ErrandRequest>.Fail(validationErrors);

        var request = await _db.Set<ErrandRequest>()
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (request is null)
            return ServiceResult<ErrandRequest>.Fail("NOT_FOUND", string.Empty, "Request was not found.");

        try
        {
            request.UpdateDetails(
                actorUserId,
                dto.Title,
                dto.Description,
                dto.Category,
                dto.Lat,
                dto.Lng,
                dto.DeadlineUtc,
                dto.Fee,
                dto.ItemBudget,
                dto.ExactAddress);

            await _db.SaveChangesAsync(cancellationToken);
            return ServiceResult<ErrandRequest>.Ok(request);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<ErrandRequest>.Fail("CONCURRENCY", string.Empty, TaskErrorMessages.E303);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return ServiceResult<ErrandRequest>.Fail("VALIDATION", string.Empty, ex.Message);
        }
    }

    // kinukuha ung open requests sa sariling community ng user, naka-exclude ung mga blocked users
    public async Task<IReadOnlyList<RequestSummaryDto>> GetCommunityFeedAsync(
        Guid viewerUserId,
        RequestCategory? category = null,
        string? sortBy = null,
        CancellationToken cancellationToken = default)
    {
        // asnotracking pra mas mabilis ung query kasi read-only lng naman, di magssave
        var viewer = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == viewerUserId)
            .Select(u => new { u.Id, u.CommunityId, u.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (viewer is null || viewer.CommunityId is null || viewer.Status == AccountStatus.Suspended)
            return Array.Empty<RequestSummaryDto>();

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        // kinukuha pareho ung binlock ng viewer at ung mga nagblock sa viewer pra di sila magkita sa feed
        var blockedUserIds = await _db.Set<UserBlock>()
            .AsNoTracking()
            .Where(b => b.BlockerId == viewerUserId || b.BlockedId == viewerUserId)
            .Select(b => b.BlockerId == viewerUserId ? b.BlockedId : b.BlockerId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var query = _db.Set<ErrandRequest>()
            .AsNoTracking()
            .Where(r =>
                r.CommunityId == viewer.CommunityId.Value &&
                r.Status == RequestStatus.Open &&
                r.DeadlineUtc > utcNow &&
                !blockedUserIds.Contains(r.RequesterId));

        if (category.HasValue)
            query = query.Where(r => r.Category == category.Value);

        // fallback to soonest deadline pag empty or unknown sortBy
        var orderedQuery = sortBy?.Trim().ToLowerInvariant() switch
        {
            "fee" => query.OrderByDescending(r => r.Fee).ThenBy(r => r.DeadlineUtc),
            "newest" => query.OrderByDescending(r => r.CreatedAtUtc),
            _ => query.OrderBy(r => r.DeadlineUtc)
        };

        var rawItems = await orderedQuery
            .Select(r => new
            {
                r.Id,
                r.RequesterId,
                RequesterName = r.Requester != null ? r.Requester.FullName : string.Empty,
                r.CommunityId,
                r.Title,
                r.Category,
                r.Lat,
                r.Lng,
                HasCommunity = r.Community != null,
                CenterLat = r.Community != null ? r.Community.CenterLat : 0.0,
                CenterLng = r.Community != null ? r.Community.CenterLng : 0.0,
                r.DeadlineUtc,
                r.Fee,
                r.ItemBudget,
                r.Status,
                r.CreatedAtUtc
            })
            .ToListAsync(cancellationToken);

        return rawItems
            .Select(r => new RequestSummaryDto(
                r.Id,
                r.RequesterId,
                r.RequesterName,
                r.CommunityId,
                r.Title,
                r.Category,
                r.HasCommunity ? r.CenterLat : ErrandRequest.MaskCoordinate(r.Lat),
                r.HasCommunity ? r.CenterLng : ErrandRequest.MaskCoordinate(r.Lng),
                r.DeadlineUtc,
                r.Fee,
                r.ItemBudget,
                r.Status,
                r.CreatedAtUtc))
            .ToList();
    }

    // detalye ng isang request: may community/block access check, at nakatago ung exactaddress at coords kung di pa confirmed
    public async Task<RequestDetailDto?> GetRequestByIdAsync(
        Guid requestId,
        Guid viewerUserId,
        bool isAdmin = false,
        CancellationToken cancellationToken = default)
    {
        var request = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .Include(r => r.Requester)
            .Include(r => r.Helper)
            .Include(r => r.Community)
            .Include(r => r.Transaction)
            .Include(r => r.Ratings)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (request is null)
            return null;

        var isParticipant = viewerUserId == request.RequesterId
            || (request.HelperId.HasValue && viewerUserId == request.HelperId.Value);

        // bawal silipin ng non-member ng community o ng naka-block na user (pwera lng kung participant o admin)
        if (!isAdmin && !isParticipant)
        {
            var viewer = await _db.Users
                .AsNoTracking()
                .Where(u => u.Id == viewerUserId)
                .Select(u => new { u.CommunityId, u.Status })
                .FirstOrDefaultAsync(cancellationToken);

            if (viewer is null || viewer.Status == AccountStatus.Suspended || viewer.CommunityId != request.CommunityId)
                return null;

            var isBlocked = await _db.Set<UserBlock>()
                .AsNoTracking()
                .AnyAsync(b =>
                    (b.BlockerId == viewerUserId && b.BlockedId == request.RequesterId) ||
                    (b.BlockerId == request.RequesterId && b.BlockedId == viewerUserId),
                    cancellationToken);

            if (isBlocked)
                return null;
        }

        var revealExactLocation = request.CanViewExactAddress(viewerUserId);
        var maskedLat = request.Community?.CenterLat ?? ErrandRequest.MaskCoordinate(request.Lat);
        var maskedLng = request.Community?.CenterLng ?? ErrandRequest.MaskCoordinate(request.Lng);

        var requesterConfirmedPayment = request.Transaction?.RequesterConfirmed ?? false;
        var helperConfirmedPayment = request.Transaction?.HelperConfirmed ?? false;
        var isPaymentFullyConfirmed = request.Transaction?.IsFullyConfirmed ?? false;
        var currentUserHasRated = request.Ratings.Any(r => r.RaterId == viewerUserId);

        return new RequestDetailDto(
            request.Id,
            request.RequesterId,
            request.Requester?.FullName ?? string.Empty,
            request.HelperId,
            request.Helper?.FullName,
            request.CommunityId,
            request.Title,
            request.Description,
            request.Category,
            revealExactLocation ? request.Lat : maskedLat,
            revealExactLocation ? request.Lng : maskedLng,
            revealExactLocation ? request.ExactAddress : null,
            request.DeadlineUtc,
            request.Fee,
            request.ItemBudget,
            request.Status,
            request.AcceptedAtUtc,
            request.ConfirmedAtUtc,
            request.DeliveredAtUtc,
            request.CompletedAtUtc,
            request.CreatedAtUtc,
            requesterConfirmedPayment,
            helperConfirmedPayment,
            isPaymentFullyConfirmed,
            currentUserHasRated);
    }

    // read-only lookup ng verification status pra alam ng feed kung ipapakita pa ung verify banner
    public async Task<VerificationStatus> GetUserVerificationStatusAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.VerificationStatus)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RequestSummaryDto>> GetRequesterRequestsAsync(
        Guid requesterId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .Where(r => r.RequesterId == requesterId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => new RequestSummaryDto(
                r.Id,
                r.RequesterId,
                r.Requester != null ? r.Requester.FullName : string.Empty,
                r.CommunityId,
                r.Title,
                r.Category,
                r.Lat,
                r.Lng,
                r.DeadlineUtc,
                r.Fee,
                r.ItemBudget,
                r.Status,
                r.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RequestSummaryDto>> GetHelperActiveTasksAsync(
        Guid helperId,
        CancellationToken cancellationToken = default)
    {
        var rawItems = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .Where(r => r.HelperId == helperId && ActiveHelperStatuses.Contains(r.Status))
            .OrderBy(r => r.DeadlineUtc)
            .Select(r => new
            {
                r.Id,
                r.RequesterId,
                RequesterName = r.Requester != null ? r.Requester.FullName : string.Empty,
                r.CommunityId,
                r.Title,
                r.Category,
                r.Lat,
                r.Lng,
                HasCommunity = r.Community != null,
                CenterLat = r.Community != null ? r.Community.CenterLat : 0.0,
                CenterLng = r.Community != null ? r.Community.CenterLng : 0.0,
                r.DeadlineUtc,
                r.Fee,
                r.ItemBudget,
                r.Status,
                r.CreatedAtUtc
            })
            .ToListAsync(cancellationToken);

        return rawItems
            .Select(r =>
            {
                var maskLocation = r.Status == RequestStatus.PendingConfirmation;
                var lat = maskLocation
                    ? (r.HasCommunity ? r.CenterLat : ErrandRequest.MaskCoordinate(r.Lat))
                    : r.Lat;
                var lng = maskLocation
                    ? (r.HasCommunity ? r.CenterLng : ErrandRequest.MaskCoordinate(r.Lng))
                    : r.Lng;

                return new RequestSummaryDto(
                    r.Id,
                    r.RequesterId,
                    r.RequesterName,
                    r.CommunityId,
                    r.Title,
                    r.Category,
                    lat,
                    lng,
                    r.DeadlineUtc,
                    r.Fee,
                    r.ItemBudget,
                    r.Status,
                    r.CreatedAtUtc);
            })
            .ToList();
    }

    // task acceptance ng helper - may check sa id verification (e-301), max 3 active tasks (e-302), block check, at xmin concurrency (e-303)
    public async Task<ServiceResult<ErrandRequest>> AcceptRequestAsync(
        Guid requestId,
        Guid helperId,
        CancellationToken cancellationToken = default)
    {
        var helper = await _db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == helperId, cancellationToken);

        if (helper is null)
            return ServiceResult<ErrandRequest>.Fail("AUTH", string.Empty, "Helper account was not found.");

        if (helper.Status == AccountStatus.Suspended)
            return ServiceResult<ErrandRequest>.Fail("E-501", string.Empty, TaskErrorMessages.E501);

        if (helper.VerificationStatus != VerificationStatus.Verified)
            return ServiceResult<ErrandRequest>.Fail("E-301", string.Empty, TaskErrorMessages.E301);

        var activeTaskCount = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .CountAsync(r => r.HelperId == helperId && ActiveHelperStatuses.Contains(r.Status), cancellationToken);

        if (activeTaskCount >= MaxActiveHelperTasks)
            return ServiceResult<ErrandRequest>.Fail("E-302", string.Empty, TaskErrorMessages.E302);

        var request = await _db.Set<ErrandRequest>()
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (request is null || request.Status != RequestStatus.Open)
            return ServiceResult<ErrandRequest>.Fail("E-303", string.Empty, TaskErrorMessages.E303);

        if (helper.CommunityId is null || request.CommunityId != helper.CommunityId.Value)
            return ServiceResult<ErrandRequest>.Fail("COMMUNITY", string.Empty, "You can only accept requests in your own community.");

        var isBlocked = await _db.Set<UserBlock>()
            .AsNoTracking()
            .AnyAsync(b =>
                (b.BlockerId == request.RequesterId && b.BlockedId == helperId) ||
                (b.BlockerId == helperId && b.BlockedId == request.RequesterId),
                cancellationToken);

        if (isBlocked)
            return ServiceResult<ErrandRequest>.Fail("E-303", string.Empty, TaskErrorMessages.E303);

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        try
        {
            request.AcceptByHelper(helperId, utcNow);
            AddNotification(
                request.RequesterId,
                NotificationType.HelperOffered,
                $"{helper.FullName} offered to help with \"{request.Title}\". Confirm within 5 minutes.",
                utcNow);
            await _db.SaveChangesAsync(cancellationToken);
            return ServiceResult<ErrandRequest>.Ok(request);
        }
        catch (DbUpdateConcurrencyException)
        {
            // pag nag-conflict ung postgresql xmin (ibig sabihin naunahan ng ibang helper), ibabalik ung e-303
            return ServiceResult<ErrandRequest>.Fail("E-303", string.Empty, TaskErrorMessages.E303);
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<ErrandRequest>.Fail("E-303", string.Empty, ex.Message);
        }
    }

    public Task<ServiceResult<ErrandRequest>> ConfirmHelperAsync(
        Guid requestId,
        Guid requesterId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        return ExecuteTransitionAsync(
            requestId,
            r => r.ConfirmHelper(requesterId, utcNow),
            r => AddNotification(
                r.HelperId!.Value,
                NotificationType.HelperConfirmed,
                $"You were confirmed for \"{r.Title}\". Exact address and chat are now available.",
                utcNow),
            cancellationToken);
    }

    public Task<ServiceResult<ErrandRequest>> DeclineHelperAsync(
        Guid requestId,
        Guid requesterId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        Guid? previousHelperId = null;

        return ExecuteTransitionAsync(
            requestId,
            r =>
            {
                previousHelperId = r.HelperId;
                r.DeclineHelper(requesterId);
            },
            r =>
            {
                if (previousHelperId.HasValue)
                {
                    AddNotification(
                        previousHelperId.Value,
                        NotificationType.HelperDeclined,
                        $"Your offer for \"{r.Title}\" was declined by the requester.",
                        utcNow);
                }
            },
            cancellationToken);
    }

    public Task<ServiceResult<ErrandRequest>> StartTaskAsync(
        Guid requestId,
        Guid helperId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        return ExecuteTransitionAsync(
            requestId,
            r => r.StartTask(helperId),
            r => AddNotification(
                r.RequesterId,
                NotificationType.TaskStarted,
                $"Your helper has started \"{r.Title}\".",
                utcNow),
            cancellationToken);
    }

    public Task<ServiceResult<ErrandRequest>> MarkDeliveredAsync(
        Guid requestId,
        Guid helperId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        return ExecuteTransitionAsync(
            requestId,
            r => r.MarkDelivered(helperId, utcNow),
            r => AddNotification(
                r.RequesterId,
                NotificationType.TaskDelivered,
                $"\"{r.Title}\" has been marked as delivered. Please confirm delivery.",
                utcNow),
            cancellationToken);
    }

    public Task<ServiceResult<ErrandRequest>> ConfirmDeliveryAsync(
        Guid requestId,
        Guid requesterId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        return ExecuteTransitionAsync(
            requestId,
            r => r.ConfirmDelivery(requesterId),
            r =>
            {
                if (r.HelperId.HasValue)
                {
                    AddNotification(
                        r.HelperId.Value,
                        NotificationType.TaskDelivered,
                        $"Delivery was confirmed for \"{r.Title}\". Please confirm cash payment once settled.",
                        utcNow);
                }
            },
            cancellationToken);
    }

    public Task<ServiceResult<ErrandRequest>> CancelRequestAsync(
        Guid requestId,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        return ExecuteTransitionAsync(
            requestId,
            r => r.Cancel(actorUserId),
            r =>
            {
                var otherPartyId = actorUserId == r.RequesterId
                    ? r.HelperId
                    : (Guid?)r.RequesterId;

                if (otherPartyId.HasValue)
                {
                    AddNotification(
                        otherPartyId.Value,
                        NotificationType.TaskCancelled,
                        $"\"{r.Title}\" was cancelled.",
                        utcNow);
                }
            },
            cancellationToken);
    }

    // background helper - ineexpire ung mga open requests na lumagpas na sa deadlineutc
    public async Task<int> ExpireOverdueRequestsAsync(CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        var overdue = await _db.Set<ErrandRequest>()
            .Where(r => r.Status == RequestStatus.Open && r.DeadlineUtc <= utcNow)
            .ToListAsync(cancellationToken);

        foreach (var request in overdue)
        {
            request.Expire(utcNow);
            AddNotification(
                request.RequesterId,
                NotificationType.TaskExpired,
                $"Your request \"{request.Title}\" expired because the deadline passed.",
                utcNow);
        }

        if (overdue.Count > 0)
            await _db.SaveChangesAsync(cancellationToken);

        return overdue.Count;
    }

    // background helper - binabalik sa open ung mga pendingconfirmation na lumagpas na sa 5-min window
    public async Task<int> ReleaseTimedOutConfirmationsAsync(CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = utcNow.Subtract(ErrandRequest.ConfirmationWindow);

        var timedOut = await _db.Set<ErrandRequest>()
            .Where(r =>
                r.Status == RequestStatus.PendingConfirmation &&
                r.AcceptedAtUtc != null &&
                r.AcceptedAtUtc < cutoff)
            .ToListAsync(cancellationToken);

        foreach (var request in timedOut)
        {
            var previousHelperId = request.HelperId;
            request.ReleaseExpiredConfirmation(utcNow);
            if (previousHelperId.HasValue)
            {
                AddNotification(
                    previousHelperId.Value,
                    NotificationType.HelperDeclined,
                    $"Confirmation timed out for \"{request.Title}\". The request was reopened.",
                    utcNow);
            }
        }

        if (timedOut.Count > 0)
            await _db.SaveChangesAsync(cancellationToken);

        return timedOut.Count;
    }

    // background helper - auto-confirm ng delivery pag lumagpas na ng 24 hrs
    public async Task<int> AutoConfirmDeliveriesAsync(CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = utcNow.Subtract(ErrandRequest.AutoConfirmDeliveryWindow);

        var pendingAutoConfirm = await _db.Set<ErrandRequest>()
            .Where(r =>
                r.Status == RequestStatus.Delivered &&
                r.DeliveredAtUtc != null &&
                r.DeliveredAtUtc <= cutoff)
            .ToListAsync(cancellationToken);

        foreach (var request in pendingAutoConfirm)
        {
            request.AutoConfirmDelivery(utcNow);
            var body = $"Delivery for \"{request.Title}\" was automatically confirmed after 24 hours. Please confirm cash payment.";
            AddNotification(request.RequesterId, NotificationType.TaskDelivered, body, utcNow);
            if (request.HelperId.HasValue)
                AddNotification(request.HelperId.Value, NotificationType.TaskDelivered, body, utcNow);
        }

        if (pendingAutoConfirm.Count > 0)
            await _db.SaveChangesAsync(cancellationToken);

        return pendingAutoConfirm.Count;
    }

    private void AddNotification(Guid userId, NotificationType type, string body, DateTime utcNow)
    {
        _db.Set<Notification>().Add(new Notification(userId, type, body, utcNow));
    }

    // shared helper pra sa lahat ng state transitions - naka-catch din ung concurrency at invalid state exceptions
    private async Task<ServiceResult<ErrandRequest>> ExecuteTransitionAsync(
        Guid requestId,
        Action<ErrandRequest> transition,
        Action<ErrandRequest>? afterTransition,
        CancellationToken cancellationToken)
    {
        var request = await _db.Set<ErrandRequest>()
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (request is null)
            return ServiceResult<ErrandRequest>.Fail("NOT_FOUND", string.Empty, "Request was not found.");

        try
        {
            transition(request);
            afterTransition?.Invoke(request);
            await _db.SaveChangesAsync(cancellationToken);
            return ServiceResult<ErrandRequest>.Ok(request);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<ErrandRequest>.Fail("CONCURRENCY", string.Empty, TaskErrorMessages.E303);
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<ErrandRequest>.Fail("STATE", string.Empty, ex.Message);
        }
    }
}
