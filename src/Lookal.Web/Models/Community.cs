namespace Lookal.Web.Models;

// inheritance - nagmamana sa baseentity pra may id at createdatutc na agad
// model to ng community kung san naka-group ung mga users at requests
public class Community : BaseEntity
{
    // encapsulation - naka private set lahat pra di basta basta mapalitan sa labas nang wla validation
    public string Name { get; private set; } = string.Empty;
    public double CenterLat { get; private set; }
    public double CenterLng { get; private set; }
    public double RadiusKm { get; private set; }
    public string InviteCode { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;

    public ICollection<ErrandRequest> Requests { get; private set; } = new List<ErrandRequest>();

    private Community()
    {
    }

    public Community(
        string name,
        double centerLat,
        double centerLng,
        double radiusKm,
        string inviteCode,
        DateTime? createdAtUtc = null)
        : base(Guid.NewGuid(), createdAtUtc ?? DateTime.UtcNow)
    {
        UpdateDetails(name, centerLat, centerLng, radiusKm);
        SetInviteCode(inviteCode);
        IsActive = true;
    }

    // encapsulation - dto lng pwedeng baguhin ung details ng community, may check muna kung valid ung lat/lng at radius
    public void UpdateDetails(string name, double centerLat, double centerLng, double radiusKm)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Community name is required.", nameof(name));

        if (centerLat is < -90 or > 90)
            throw new ArgumentOutOfRangeException(nameof(centerLat), "Latitude must be between -90 and 90.");

        if (centerLng is < -180 or > 180)
            throw new ArgumentOutOfRangeException(nameof(centerLng), "Longitude must be between -180 and 180.");

        if (radiusKm <= 0)
            throw new ArgumentOutOfRangeException(nameof(radiusKm), "Radius must be greater than zero.");

        Name = name.Trim();
        CenterLat = centerLat;
        CenterLng = centerLng;
        RadiusKm = radiusKm;
    }

    public void SetInviteCode(string inviteCode)
    {
        if (string.IsNullOrWhiteSpace(inviteCode))
            throw new ArgumentException("Invite code is required.", nameof(inviteCode));

        InviteCode = inviteCode.Trim().ToUpperInvariant();
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
