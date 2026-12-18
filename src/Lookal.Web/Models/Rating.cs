namespace Lookal.Web.Models;

// inheritance + encapsulation - mutual rating (1 to 5 stars), bawal i-rate ung sarili at valid within 7 days
public class Rating : BaseEntity
{
    public static readonly TimeSpan RatingWindow = TimeSpan.FromDays(7);

    public Guid RequestId { get; private set; }
    public Guid RaterId { get; private set; }
    public Guid RateeId { get; private set; }
    public int Stars { get; private set; }
    public string? Comment { get; private set; }

    public ErrandRequest? Request { get; private set; }
    public ApplicationUser? Rater { get; private set; }
    public ApplicationUser? Ratee { get; private set; }

    private Rating()
    {
    }

    public Rating(
        Guid requestId,
        Guid raterId,
        Guid rateeId,
        int stars,
        string? comment = null,
        DateTime? createdAtUtc = null)
        : base(Guid.NewGuid(), createdAtUtc ?? DateTime.UtcNow)
    {
        if (requestId == Guid.Empty)
            throw new ArgumentException("Request ID is required.", nameof(requestId));

        if (raterId == Guid.Empty)
            throw new ArgumentException("Rater ID is required.", nameof(raterId));

        if (rateeId == Guid.Empty)
            throw new ArgumentException("Ratee ID is required.", nameof(rateeId));

        if (raterId == rateeId)
            throw new InvalidOperationException("Users cannot rate themselves.");

        if (stars is < 1 or > 5)
            throw new ArgumentOutOfRangeException(nameof(stars), "Rating stars must be between 1 and 5.");

        RequestId = requestId;
        RaterId = raterId;
        RateeId = rateeId;
        Stars = stars;
        Comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
    }
}
