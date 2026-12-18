namespace Lookal.Web.Models;

public enum PaymentMethod
{
    Cash = 0
}

// inheritance + encapsulation - nagttrack ng cash payment confirmation ng requester at helper
public class Transaction : BaseEntity
{
    public Guid RequestId { get; private set; }
    public decimal Amount { get; private set; }
    public PaymentMethod Method { get; private set; } = PaymentMethod.Cash;
    public bool RequesterConfirmed { get; private set; }
    public bool HelperConfirmed { get; private set; }
    public DateTime? PaidAtUtc { get; private set; }

    public ErrandRequest? Request { get; private set; }

    public bool IsFullyConfirmed => RequesterConfirmed && HelperConfirmed;

    private Transaction()
    {
    }

    public Transaction(Guid requestId, decimal amount, PaymentMethod method = PaymentMethod.Cash, DateTime? createdAtUtc = null)
        : base(Guid.NewGuid(), createdAtUtc ?? DateTime.UtcNow)
    {
        if (requestId == Guid.Empty)
            throw new ArgumentException("Request ID is required.", nameof(requestId));

        if (amount < ErrandRequest.MinimumFeePhp)
            throw new ArgumentOutOfRangeException(nameof(amount), $"Amount must be at least ₱{ErrandRequest.MinimumFeePhp:0.##}.");

        RequestId = requestId;
        Amount = amount;
        Method = method;
    }

    // encapsulation - maseset lng ung paidatutc pag parehong nagconfirm si requester at helper
    public void ConfirmByRequester(DateTime utcNow)
    {
        RequesterConfirmed = true;
        TryStampPaid(utcNow);
    }

    public void ConfirmByHelper(DateTime utcNow)
    {
        HelperConfirmed = true;
        TryStampPaid(utcNow);
    }

    private void TryStampPaid(DateTime utcNow)
    {
        if (IsFullyConfirmed && PaidAtUtc is null)
            PaidAtUtc = EnsureUtc(utcNow);
    }
}
