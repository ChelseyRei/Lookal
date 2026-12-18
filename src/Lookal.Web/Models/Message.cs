namespace Lookal.Web.Models;

// inheritance - nagmamana sa baseentity, model to ng chat messages sa loob ng active task
public class Message : BaseEntity
{
    public Guid RequestId { get; private set; }
    public Guid SenderId { get; private set; }
    public string Body { get; private set; } = string.Empty;
    public DateTime SentAtUtc { get; private set; }

    public ErrandRequest? Request { get; private set; }
    public ApplicationUser? Sender { get; private set; }

    private Message()
    {
    }

    public Message(Guid requestId, Guid senderId, string body, DateTime? sentAtUtc = null)
        : base(Guid.NewGuid(), sentAtUtc ?? DateTime.UtcNow)
    {
        if (requestId == Guid.Empty)
            throw new ArgumentException("Request ID is required.", nameof(requestId));

        if (senderId == Guid.Empty)
            throw new ArgumentException("Sender ID is required.", nameof(senderId));

        if (string.IsNullOrWhiteSpace(body))
            throw new ArgumentException("Message body cannot be empty.", nameof(body));

        RequestId = requestId;
        SenderId = senderId;
        Body = body.Trim();
        SentAtUtc = CreatedAtUtc;
    }
}
