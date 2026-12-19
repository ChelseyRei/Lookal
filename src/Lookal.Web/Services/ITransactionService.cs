namespace Lookal.Web.Services;

// abstraction - interface pra sa cash payment confirmation at payment history queries
public interface ITransactionService
{
    Task<ServiceResult<TransactionDto>> ConfirmCashPaymentAsync(
        Guid requestId,
        Guid actorUserId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TransactionDto>> GetUserPaymentHistoryAsync(
        Guid userId,
        CancellationToken cancellationToken = default);

    // admin read-only view ng lahat ng transactions sa buong platform
    Task<IReadOnlyList<TransactionDto>> GetAllPaymentHistoryForAdminAsync(
        CancellationToken cancellationToken = default);
}
