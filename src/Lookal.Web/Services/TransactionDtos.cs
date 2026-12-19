using Lookal.Web.Models;

namespace Lookal.Web.Services;

// read-only dto ng cash transaction pra sa user history at admin audit view
public sealed record TransactionDto(
    Guid Id,
    Guid RequestId,
    string RequestTitle,
    Guid RequesterId,
    Guid? HelperId,
    decimal Amount,
    PaymentMethod Method,
    bool RequesterConfirmed,
    bool HelperConfirmed,
    bool IsFullyConfirmed,
    DateTime? PaidAtUtc,
    DateTime CreatedAtUtc);
