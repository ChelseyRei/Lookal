namespace Lookal.Web.Models;

// join entity pra sa user blocking, composite key (blockerid + blockedid) ung gamit kaya di na nagmana ng surrogate id
public class UserBlock
{
    public Guid BlockerId { get; private set; }
    public Guid BlockedId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; } = DateTime.UtcNow;

    public ApplicationUser? Blocker { get; private set; }
    public ApplicationUser? Blocked { get; private set; }

    private UserBlock()
    {
    }

    public UserBlock(Guid blockerId, Guid blockedId, DateTime? createdAtUtc = null)
    {
        if (blockerId == Guid.Empty)
            throw new ArgumentException("Blocker ID is required.", nameof(blockerId));

        if (blockedId == Guid.Empty)
            throw new ArgumentException("Blocked ID is required.", nameof(blockedId));

        if (blockerId == blockedId)
            throw new InvalidOperationException("A user cannot block themselves.");

        BlockerId = blockerId;
        BlockedId = blockedId;

        CreatedAtUtc = EnsureUtc(createdAtUtc ?? DateTime.UtcNow);
    }

    private static DateTime EnsureUtc(DateTime timestamp) => timestamp.Kind switch
    {
        DateTimeKind.Utc => timestamp,
        DateTimeKind.Local => timestamp.ToUniversalTime(),
        _ => DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
    };
}
