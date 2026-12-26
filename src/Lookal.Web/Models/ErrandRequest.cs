namespace Lookal.Web.Models;

public enum RequestStatus
{
    Open = 0,
    PendingConfirmation = 1,
    Accepted = 2,
    InProgress = 3,
    Delivered = 4,
    AwaitingPayment = 5,
    Paid = 6,
    Completed = 7,
    Cancelled = 8,
    Expired = 9
}

public enum RequestCategory
{
    Groceries = 0,
    Medicine = 1,
    Pickup = 2,
    Errands = 3,
    Other = 4
}

// inheritance + encapsulation - nagmamana sa baseentity, tapos naka private set ung status at fields
// pra di basta basta mabago sa labas, lahat ng status change dadaan muna sa controlled methods
public class ErrandRequest : BaseEntity
{
    public static readonly TimeSpan ConfirmationWindow = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan AutoConfirmDeliveryWindow = TimeSpan.FromHours(24);
    public const decimal MinimumFeePhp = 20.00m;

    public Guid RequesterId { get; private set; }
    public Guid? HelperId { get; private set; }
    public Guid CommunityId { get; private set; }

    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public RequestCategory Category { get; private set; }

    public double Lat { get; private set; }
    public double Lng { get; private set; }
    public string? ExactAddress { get; private set; }

    public DateTime DeadlineUtc { get; private set; }
    public decimal Fee { get; private set; }
    public decimal? ItemBudget { get; private set; }

    public RequestStatus Status { get; private set; } = RequestStatus.Open;

    public DateTime? AcceptedAtUtc { get; private set; }
    public DateTime? ConfirmedAtUtc { get; private set; }
    public DateTime? DeliveredAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }

    public ApplicationUser? Requester { get; private set; }
    public ApplicationUser? Helper { get; private set; }
    public Community? Community { get; private set; }
    public Transaction? Transaction { get; private set; }
    public ICollection<Message> Messages { get; private set; } = new List<Message>();
    public ICollection<Rating> Ratings { get; private set; } = new List<Rating>();

    private ErrandRequest()
    {
    }

    public ErrandRequest(
        Guid requesterId,
        Guid communityId,
        string title,
        string description,
        RequestCategory category,
        double lat,
        double lng,
        DateTime deadlineUtc,
        decimal fee,
        decimal? itemBudget = null,
        string? exactAddress = null,
        DateTime? createdAtUtc = null)
        : base(Guid.NewGuid(), createdAtUtc ?? DateTime.UtcNow)
    {
        if (requesterId == Guid.Empty)
            throw new ArgumentException("Requester ID is required.", nameof(requesterId));

        if (communityId == Guid.Empty)
            throw new ArgumentException("Community ID is required.", nameof(communityId));

        RequesterId = requesterId;
        CommunityId = communityId;
        Status = RequestStatus.Open;

        ApplyDetails(title, description, category, lat, lng, deadlineUtc, fee, itemBudget, exactAddress);
    }

    // encapsulation - pwedeng i-edit ng requester ung post habang open pa lng ung status
    public void UpdateDetails(
        Guid actorUserId,
        string title,
        string description,
        RequestCategory category,
        double lat,
        double lng,
        DateTime deadlineUtc,
        decimal fee,
        decimal? itemBudget = null,
        string? exactAddress = null)
    {
        if (actorUserId != RequesterId)
            throw new InvalidOperationException("Only the requester can edit this request.");

        if (Status != RequestStatus.Open)
            throw new InvalidOperationException($"Cannot edit a request while its status is {Status}.");

        ApplyDetails(title, description, category, lat, lng, deadlineUtc, fee, itemBudget, exactAddress);
    }

    // open -> pendingconfirmation (bawal i-accept ng requester ung sarili nyang post)
    public void AcceptByHelper(Guid helperId, DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);

        if (helperId == Guid.Empty)
            throw new ArgumentException("Helper ID is required.", nameof(helperId));

        if (helperId == RequesterId)
            throw new InvalidOperationException("Requesters cannot accept their own tasks.");

        if (Status != RequestStatus.Open)
            throw new InvalidOperationException($"Request cannot be accepted when its status is {Status}.");

        if (now >= DeadlineUtc)
            throw new InvalidOperationException("Cannot accept a request whose deadline has already passed.");

        HelperId = helperId;
        AcceptedAtUtc = now;
        Status = RequestStatus.PendingConfirmation;
    }

    // pendingconfirmation -> accepted within 5 mins (dto magbubukas chat at exact address)
    public void ConfirmHelper(Guid requesterId, DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);

        if (requesterId != RequesterId)
            throw new InvalidOperationException("Only the requester can confirm a helper.");

        if (Status != RequestStatus.PendingConfirmation || HelperId is null || AcceptedAtUtc is null)
            throw new InvalidOperationException($"Cannot confirm helper when status is {Status}.");

        if (now > AcceptedAtUtc.Value.Add(ConfirmationWindow))
            throw new InvalidOperationException("The 5-minute confirmation window has expired.");

        ConfirmedAtUtc = now;
        Status = RequestStatus.Accepted;
    }

    // pag dinecline ng requester ung helper, balik sa open ung task at tanggal ung helperid
    public void DeclineHelper(Guid requesterId)
    {
        if (requesterId != RequesterId)
            throw new InvalidOperationException("Only the requester can decline a helper.");

        if (Status != RequestStatus.PendingConfirmation)
            throw new InvalidOperationException($"Cannot decline a helper when status is {Status}.");

        HelperId = null;
        AcceptedAtUtc = null;
        Status = RequestStatus.Open;
    }

    // pag lumagpas na sa 5 mins at di nagconfirm si requester, ibabalik ulit sa open pra makuha ng iba
    public void ReleaseExpiredConfirmation(DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);

        if (Status != RequestStatus.PendingConfirmation || AcceptedAtUtc is null)
            throw new InvalidOperationException($"Cannot release confirmation when status is {Status}.");

        if (now <= AcceptedAtUtc.Value.Add(ConfirmationWindow))
            throw new InvalidOperationException("The 5-minute confirmation window has not yet expired.");

        HelperId = null;
        AcceptedAtUtc = null;
        Status = RequestStatus.Open;
    }

    // accepted -> inprogress
    public void StartTask(Guid helperId)
    {
        if (HelperId is null || helperId != HelperId)
            throw new InvalidOperationException("Only the confirmed helper can start this task.");

        if (Status != RequestStatus.Accepted)
            throw new InvalidOperationException($"Task cannot be started when its status is {Status}.");

        Status = RequestStatus.InProgress;
    }

    // inprogress -> delivered
    public void MarkDelivered(Guid helperId, DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);

        if (HelperId is null || helperId != HelperId)
            throw new InvalidOperationException("Only the assigned helper can mark this task as delivered.");

        if (Status != RequestStatus.InProgress)
            throw new InvalidOperationException($"Task cannot be marked delivered when its status is {Status}.");

        DeliveredAtUtc = now;
        Status = RequestStatus.Delivered;
    }

    // delivered -> awaitingpayment
    public void ConfirmDelivery(Guid requesterId)
    {
        if (requesterId != RequesterId)
            throw new InvalidOperationException("Only the requester can confirm delivery.");

        if (Status != RequestStatus.Delivered)
            throw new InvalidOperationException($"Delivery cannot be confirmed when status is {Status}.");

        Status = RequestStatus.AwaitingPayment;
    }

    // auto-confirm pag lumagpas na ng 24 hrs mula delivery
    public void AutoConfirmDelivery(DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);

        if (Status != RequestStatus.Delivered || DeliveredAtUtc is null)
            throw new InvalidOperationException($"Cannot auto-confirm delivery when status is {Status}.");

        if (now < DeliveredAtUtc.Value.Add(AutoConfirmDeliveryWindow))
            throw new InvalidOperationException("24 hours have not yet elapsed since delivery.");

        Status = RequestStatus.AwaitingPayment;
    }

    // awaitingpayment -> paid (pag parehong nagconfirm ng cash)
    public void MarkPaid()
    {
        if (Status != RequestStatus.AwaitingPayment)
            throw new InvalidOperationException($"Cannot mark as paid when status is {Status}.");

        Status = RequestStatus.Paid;
    }

    // paid -> completed (pag tapos na mutual ratings)
    public void Complete(DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);

        if (Status != RequestStatus.Paid)
            throw new InvalidOperationException($"Cannot complete task when status is {Status}.");

        CompletedAtUtc = now;
        Status = RequestStatus.Completed;
    }

    // auto-complete ng paid task pag lumagpas na ung 7-day rating window kahit isang party lng (o wala) ung nag-rate
    public void AutoCompleteAfterRatingWindow(DateTime utcNow, DateTime? paidAtUtc = null)
    {
        var now = EnsureUtc(utcNow);

        if (Status != RequestStatus.Paid)
            throw new InvalidOperationException($"Cannot auto-complete task when status is {Status}.");

        var anchor = EnsureUtc(paidAtUtc ?? DeliveredAtUtc ?? CreatedAtUtc);
        if (now <= anchor.Add(Rating.RatingWindow))
            throw new InvalidOperationException("The 7-day rating window has not yet elapsed.");

        CompletedAtUtc = now;
        Status = RequestStatus.Completed;
    }

    // pwedeng i-cancel ng requester o assigned helper hangga't di pa delivered
    public void Cancel(Guid actorUserId)
    {
        var isParticipant = actorUserId == RequesterId || (HelperId.HasValue && actorUserId == HelperId.Value);
        if (!isParticipant)
            throw new InvalidOperationException("Only the requester or assigned helper can cancel this request.");

        if (Status is not (RequestStatus.Open or RequestStatus.PendingConfirmation or RequestStatus.Accepted or RequestStatus.InProgress))
            throw new InvalidOperationException($"Cannot cancel a request when its status is {Status}.");

        Status = RequestStatus.Cancelled;
    }

    // admin moderation - ginagamit ng remove action pra i-cancel/itago ung nireport na request
    public void RemoveByAdmin()
    {
        if (Status is RequestStatus.Completed or RequestStatus.Paid or RequestStatus.Cancelled or RequestStatus.Expired)
            throw new InvalidOperationException($"Cannot remove a request when its status is {Status}.");

        Status = RequestStatus.Cancelled;
    }

    // mag-eexpire ung open request pag lumagpas na ung deadlineutc
    public void Expire(DateTime utcNow)
    {
        var now = EnsureUtc(utcNow);

        if (Status != RequestStatus.Open)
            throw new InvalidOperationException($"Only Open requests can expire. Current status: {Status}.");

        if (now < DeadlineUtc)
            throw new InvalidOperationException("Request deadline has not yet passed.");

        Status = RequestStatus.Expired;
    }

    // privacy check - requester lng at confirmed helper (pag accepted na) ung makakakita ng exact address
    public bool CanViewExactAddress(Guid viewerUserId)
    {
        if (viewerUserId == RequesterId)
            return true;

        return HelperId.HasValue
            && viewerUserId == HelperId.Value
            && Status is RequestStatus.Accepted
                or RequestStatus.InProgress
                or RequestStatus.Delivered
                or RequestStatus.AwaitingPayment
                or RequestStatus.Paid
                or RequestStatus.Completed;
    }

    // fallback coordinate masking (~1.1 km precision) when community center coordinates are unavailable
    public static double MaskCoordinate(double coordinate) =>
        Math.Round(coordinate, 2, MidpointRounding.AwayFromZero);

    private void ApplyDetails(
        string title,
        string description,
        RequestCategory category,
        double lat,
        double lng,
        DateTime deadlineUtc,
        decimal fee,
        decimal? itemBudget,
        string? exactAddress)
    {
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Request title is required.", nameof(title));

        if (string.IsNullOrWhiteSpace(description))
            throw new ArgumentException("Request description is required.", nameof(description));

        if (lat is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(lat), "Latitude must be between -90 and 90.");

        if (lng is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(lng), "Longitude must be between -180 and 180.");

        if (fee < MinimumFeePhp)
            throw new ArgumentOutOfRangeException(nameof(fee), $"Fee must be at least ₱{MinimumFeePhp:0.##}.");

        if (itemBudget.HasValue && itemBudget.Value < 0)
            throw new ArgumentOutOfRangeException(nameof(itemBudget), "Item budget cannot be negative.");

        Title = title.Trim();
        Description = description.Trim();
        Category = category;
        Lat = lat;
        Lng = lng;
        DeadlineUtc = EnsureUtc(deadlineUtc);
        Fee = fee;
        ItemBudget = itemBudget;
        ExactAddress = string.IsNullOrWhiteSpace(exactAddress) ? null : exactAddress.Trim();
    }
}
