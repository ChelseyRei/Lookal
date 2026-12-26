namespace Lookal.Web.Models;

public enum NotificationType
{
    HelperOffered = 0,
    HelperConfirmed = 1,
    HelperDeclined = 2,
    TaskStarted = 3,
    TaskDelivered = 4,
    PaymentConfirmed = 5,
    TaskCompleted = 6,
    TaskCancelled = 7,
    TaskExpired = 8,
    VerificationUpdated = 9,
    AccountWarning = 10,
    ReportResolved = 11,
    VerificationSubmitted = 12,
    ReportSubmitted = 13
}

// inheritance + encapsulation - in-app notification sa mga task updates, naka private set ung isread
public class Notification : BaseEntity
{
    public Guid UserId { get; private set; }
    public Guid? RequestId { get; private set; }
    public NotificationType Type { get; private set; }
    public string Body { get; private set; } = string.Empty;
    public bool IsRead { get; private set; }

    public ApplicationUser? User { get; private set; }
    public ErrandRequest? Request { get; private set; }

    private Notification()
    {
    }

    public Notification(
        Guid userId,
        NotificationType type,
        string body,
        DateTime? createdAtUtc = null,
        Guid? requestId = null)
        : base(Guid.NewGuid(), createdAtUtc ?? DateTime.UtcNow)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("User ID is required.", nameof(userId));

        if (string.IsNullOrWhiteSpace(body))
            throw new ArgumentException("Notification body is required.", nameof(body));

        UserId = userId;
        RequestId = requestId.HasValue && requestId.Value != Guid.Empty ? requestId.Value : null;
        Type = type;
        Body = body.Trim();
        IsRead = false;
    }

    public void MarkAsRead() => IsRead = true;
}
