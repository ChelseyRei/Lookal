namespace Lookal.Web.Models;

// inheritance - lahat ng models nagmamana ng id at createdatutc dto pra di paulit ulit
// abstract sya kasi di naman to gagawan ng sariling instance, base class lng talaga
public abstract class BaseEntity
{
    public Guid Id { get; protected set; } = Guid.NewGuid();

    public DateTime CreatedAtUtc { get; protected set; } = DateTime.UtcNow;

    protected BaseEntity()
    {
    }

    protected BaseEntity(Guid id, DateTime createdAtUtc)
    {
        Id = id == Guid.Empty ? Guid.NewGuid() : id;
        CreatedAtUtc = EnsureUtc(createdAtUtc);
    }

    // sinisigurado na laging utc ung timestamp pra tugma sa postgresql at sa pst conversion ng frontend
    protected static DateTime EnsureUtc(DateTime timestamp) => timestamp.Kind switch
    {
        DateTimeKind.Utc => timestamp,
        DateTimeKind.Local => timestamp.ToUniversalTime(),
        _ => DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
    };
}
