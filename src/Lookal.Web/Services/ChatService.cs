using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng ichatservice - naka-gate ung chat sa requester at confirmed helper lng,
// bukas lng mula accepted hanggang 24 hrs after payment/completion, at admin read-only lng pag may open report
public sealed class ChatService : IChatService
{
    public static readonly TimeSpan PostCompletionChatWindow = TimeSpan.FromHours(24);
    public const int MaxMessageLength = 2000;

    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;

    public ChatService(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // magsesend ng message - requester o assigned helper lng pwedeng mag-send habang bukas ung chat
    public async Task<ServiceResult<MessageDto>> SendMessageAsync(
        Guid senderId,
        SendMessageDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (string.IsNullOrWhiteSpace(dto.Body))
            return ServiceResult<MessageDto>.Fail("EMPTY_MESSAGE", nameof(dto.Body), "Message body cannot be empty.");

        if (dto.Body.Trim().Length > MaxMessageLength)
            return ServiceResult<MessageDto>.Fail("MESSAGE_TOO_LONG", nameof(dto.Body), $"Message cannot exceed {MaxMessageLength} characters.");

        var sender = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == senderId)
            .Select(u => new { u.Id, u.FullName, u.Status })
            .FirstOrDefaultAsync(cancellationToken);

        if (sender is null)
            return ServiceResult<MessageDto>.Fail("AUTH", string.Empty, "Sender account was not found.");

        if (sender.Status == AccountStatus.Suspended)
            return ServiceResult<MessageDto>.Fail("E-501", string.Empty, TaskErrorMessages.E501);

        // asnotracking kasi read-only lng ung request check dto, kasama transaction pra sa 24-hr post-payment close check
        var request = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .Include(r => r.Transaction)
            .FirstOrDefaultAsync(r => r.Id == dto.RequestId, cancellationToken);

        if (request is null)
            return ServiceResult<MessageDto>.Fail("NOT_FOUND", string.Empty, "Request was not found.");

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var accessError = ValidateParticipantChatAccess(request, senderId, utcNow);
        if (accessError is not null)
            return ServiceResult<MessageDto>.Fail(accessError.Code, accessError.Field, accessError.Message);

        var message = new Message(request.Id, senderId, dto.Body, utcNow);

        _db.Set<Message>().Add(message);
        await _db.SaveChangesAsync(cancellationToken);

        return ServiceResult<MessageDto>.Ok(new MessageDto(
            message.Id,
            message.RequestId,
            message.SenderId,
            sender.FullName,
            message.Body,
            message.SentAtUtc));
    }

    // kinukuha ung chat messages pra sa requester o assigned helper (asnotracking + sorted by sentatutc)
    public async Task<ServiceResult<IReadOnlyList<MessageDto>>> GetMessagesAsync(
        Guid requestId,
        Guid viewerUserId,
        CancellationToken cancellationToken = default)
    {
        var request = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .Include(r => r.Transaction)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (request is null)
            return ServiceResult<IReadOnlyList<MessageDto>>.Fail("NOT_FOUND", string.Empty, "Request was not found.");

        var accessError = ValidateParticipantChatAccess(request, viewerUserId, _timeProvider.GetUtcNow().UtcDateTime);
        if (accessError is not null)
            return ServiceResult<IReadOnlyList<MessageDto>>.Fail(accessError.Code, accessError.Field, accessError.Message);

        var messages = await QueryMessagesAsync(requestId, cancellationToken);
        return ServiceResult<IReadOnlyList<MessageDto>>.Ok(messages);
    }

    // admin read-only audit view - makikita lng ng admin ung chat pag confirmed admin role at may open report pra sa task o participants
    public async Task<ServiceResult<IReadOnlyList<MessageDto>>> GetMessagesForAdminAsync(
        Guid requestId,
        Guid adminUserId,
        CancellationToken cancellationToken = default)
    {
        if (adminUserId == Guid.Empty)
            return ServiceResult<IReadOnlyList<MessageDto>>.Fail("AUTH", string.Empty, "Admin user ID is required.");

        if (!await AdminRoleChecker.IsAdminAsync(_db, adminUserId, cancellationToken))
        {
            return ServiceResult<IReadOnlyList<MessageDto>>.Fail(
                "FORBIDDEN",
                string.Empty,
                "Administrator privileges are required to audit task chat.");
        }

        var request = await _db.Set<ErrandRequest>()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (request is null)
            return ServiceResult<IReadOnlyList<MessageDto>>.Fail("NOT_FOUND", string.Empty, "Request was not found.");

        // check kung may open report na tumuturo sa request, sa requester/helper, o sa message ng task na to
        var requestMessageIds = await _db.Set<Message>()
            .AsNoTracking()
            .Where(m => m.RequestId == requestId)
            .Select(m => m.Id)
            .ToListAsync(cancellationToken);

        var hasOpenReport = await _db.Set<Report>()
            .AsNoTracking()
            .AnyAsync(r =>
                r.Status == ReportStatus.Open &&
                (
                    (r.TargetType == ReportTargetType.Request && r.TargetId == requestId) ||
                    (r.TargetType == ReportTargetType.User && (r.TargetId == request.RequesterId || (request.HelperId.HasValue && r.TargetId == request.HelperId.Value))) ||
                    (r.TargetType == ReportTargetType.Message && requestMessageIds.Contains(r.TargetId))
                ),
                cancellationToken);

        if (!hasOpenReport)
            return ServiceResult<IReadOnlyList<MessageDto>>.Fail(
                "FORBIDDEN",
                string.Empty,
                "Admins can only view task chat when an open report exists.");

        var messages = await QueryMessagesAsync(requestId, cancellationToken);
        return ServiceResult<IReadOnlyList<MessageDto>>.Ok(messages);
    }

    // asnotracking query pra mabilis at chronological order (sentatutc) ung chat messages
    private async Task<IReadOnlyList<MessageDto>> QueryMessagesAsync(
        Guid requestId,
        CancellationToken cancellationToken)
    {
        return await _db.Set<Message>()
            .AsNoTracking()
            .Where(m => m.RequestId == requestId)
            .OrderBy(m => m.SentAtUtc)
            .Select(m => new MessageDto(
                m.Id,
                m.RequestId,
                m.SenderId,
                m.Sender != null ? m.Sender.FullName : string.Empty,
                m.Body,
                m.SentAtUtc))
            .ToListAsync(cancellationToken);
    }

    // nagccheck kung participant ba ung user at kung nasa allowed status + 24-hour window pa ung chat
    internal static TaskValidationError? ValidateParticipantChatAccess(
        ErrandRequest request,
        Guid userId,
        DateTime utcNow)
    {
        var isParticipant = userId == request.RequesterId
            || (request.HelperId.HasValue && userId == request.HelperId.Value);

        if (!isParticipant)
            return new TaskValidationError("FORBIDDEN", string.Empty, "Only the requester and assigned helper can access this chat.");

        var isChatStatus = request.Status is RequestStatus.Accepted
            or RequestStatus.InProgress
            or RequestStatus.Delivered
            or RequestStatus.AwaitingPayment
            or RequestStatus.Paid
            or RequestStatus.Completed;

        if (!isChatStatus)
            return new TaskValidationError("CHAT_CLOSED", string.Empty, "Chat is only available after a helper is confirmed.");

        // pag paid o completed na ung task, magsasara na ung chat 24 hrs mula paidatutc (o completedatutc fallback)
        var closeAnchorUtc = request.Transaction?.PaidAtUtc ?? request.CompletedAtUtc;
        if (request.Status is RequestStatus.Paid or RequestStatus.Completed
            && closeAnchorUtc.HasValue
            && utcNow > closeAnchorUtc.Value.Add(PostCompletionChatWindow))
        {
            return new TaskValidationError("CHAT_EXPIRED", string.Empty, "Chat closes 24 hours after task completion.");
        }

        return null;
    }
}
