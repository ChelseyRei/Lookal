using Lookal.Web.Data;
using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Services;

// implementation ng itransactionservice - hinahandle ung dual cash confirmation ng requester at helper
// pag parehong nagconfirm, maseset ung paidatutc at magiging paid ung status ng errandrequest
public sealed class TransactionService : ITransactionService
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;

    public TransactionService(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    // nagrerecord ng cash confirmation galing sa requester o helper
    public async Task<ServiceResult<TransactionDto>> ConfirmCashPaymentAsync(
        Guid requestId,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        var request = await _db.Set<ErrandRequest>()
            .Include(r => r.Transaction)
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

        if (request is null)
            return ServiceResult<TransactionDto>.Fail("NOT_FOUND", string.Empty, "Request was not found.");

        var isRequester = actorUserId == request.RequesterId;
        var isHelper = request.HelperId.HasValue && actorUserId == request.HelperId.Value;

        if (!isRequester && !isHelper)
            return ServiceResult<TransactionDto>.Fail("FORBIDDEN", string.Empty, "Only the requester or assigned helper can confirm payment.");

        if (request.Status is not (RequestStatus.Delivered or RequestStatus.AwaitingPayment or RequestStatus.Paid or RequestStatus.Completed))
            return ServiceResult<TransactionDto>.Fail("INVALID_STATUS", string.Empty, "Payment can only be confirmed once the task is delivered.");

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        // pag nagconfirm ng bayad ung requester habang delivered pa ung status, automatic na rin naconfirm ung delivery
        if (request.Status == RequestStatus.Delivered && isRequester)
            request.ConfirmDelivery(actorUserId);

        var transaction = request.Transaction;
        if (transaction is null)
        {
            transaction = new Transaction(request.Id, request.Fee, PaymentMethod.Cash, utcNow);
            _db.Set<Transaction>().Add(transaction);
        }

        // encapsulation - sa loob ng transaction entity na mismo naseset ung paidatutc pag parehong confirmed
        var alreadyConfirmedByActor = isRequester ? transaction.RequesterConfirmed : transaction.HelperConfirmed;
        var wasFullyConfirmed = transaction.IsFullyConfirmed;

        if (isRequester)
            transaction.ConfirmByRequester(utcNow);
        else
            transaction.ConfirmByHelper(utcNow);

        // pag parehong nagconfirm at awaitingpayment pa ung task, itransition na sa paid
        if (transaction.IsFullyConfirmed && request.Status == RequestStatus.AwaitingPayment)
            request.MarkPaid();

        if (!alreadyConfirmedByActor)
        {
            if (!wasFullyConfirmed && transaction.IsFullyConfirmed)
            {
                var body = $"Cash payment for \"{request.Title}\" is confirmed by both parties. You can now rate each other.";
                _db.Set<Notification>().Add(new Notification(request.RequesterId, NotificationType.PaymentConfirmed, body, utcNow));
                if (request.HelperId.HasValue)
                    _db.Set<Notification>().Add(new Notification(request.HelperId.Value, NotificationType.PaymentConfirmed, body, utcNow));
            }
            else
            {
                var otherPartyId = isRequester ? request.HelperId : (Guid?)request.RequesterId;
                if (otherPartyId.HasValue)
                {
                    _db.Set<Notification>().Add(new Notification(
                        otherPartyId.Value,
                        NotificationType.PaymentConfirmed,
                        $"The other party confirmed cash payment for \"{request.Title}\". Please confirm on your end.",
                        utcNow));
                }
            }
        }

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<TransactionDto>.Fail(
                "CONCURRENCY",
                string.Empty,
                "Payment confirmation conflicted with another update. Please try again.");
        }
        catch (DbUpdateException)
        {
            return ServiceResult<TransactionDto>.Fail(
                "CONCURRENCY",
                string.Empty,
                "Payment confirmation conflicted with another update. Please try again.");
        }

        return ServiceResult<TransactionDto>.Ok(ToDto(transaction, request));
    }

    // sariling payment history ng requester o helper (asnotracking pra mabilis kasi read-only lng)
    public async Task<IReadOnlyList<TransactionDto>> GetUserPaymentHistoryAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<Transaction>()
            .AsNoTracking()
            .Where(t => t.Request != null && (t.Request.RequesterId == userId || t.Request.HelperId == userId))
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new TransactionDto(
                t.Id,
                t.RequestId,
                t.Request != null ? t.Request.Title : string.Empty,
                t.Request != null ? t.Request.RequesterId : Guid.Empty,
                t.Request != null ? t.Request.HelperId : null,
                t.Amount,
                t.Method,
                t.RequesterConfirmed,
                t.HelperConfirmed,
                t.RequesterConfirmed && t.HelperConfirmed,
                t.PaidAtUtc,
                t.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    // admin read-only view ng lahat ng transactions (asnotracking kasi di naman nageedit)
    public async Task<IReadOnlyList<TransactionDto>> GetAllPaymentHistoryForAdminAsync(
        CancellationToken cancellationToken = default)
    {
        return await _db.Set<Transaction>()
            .AsNoTracking()
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new TransactionDto(
                t.Id,
                t.RequestId,
                t.Request != null ? t.Request.Title : string.Empty,
                t.Request != null ? t.Request.RequesterId : Guid.Empty,
                t.Request != null ? t.Request.HelperId : null,
                t.Amount,
                t.Method,
                t.RequesterConfirmed,
                t.HelperConfirmed,
                t.RequesterConfirmed && t.HelperConfirmed,
                t.PaidAtUtc,
                t.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    private static TransactionDto ToDto(Transaction t, ErrandRequest r) =>
        new(
            t.Id,
            t.RequestId,
            r.Title,
            r.RequesterId,
            r.HelperId,
            t.Amount,
            t.Method,
            t.RequesterConfirmed,
            t.HelperConfirmed,
            t.IsFullyConfirmed,
            t.PaidAtUtc,
            t.CreatedAtUtc);
}
