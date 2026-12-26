namespace Lookal.Web.Models;

public enum ReportTargetType
{
    User = 0,
    Request = 1,
    Message = 2
}

public enum ReportStatus
{
    Open = 0,
    Dismissed = 1,
    Warned = 2,
    Suspended = 3,
    Removed = 4
}

// inheritance + encapsulation - report model pra sa moderation ng admin (dismiss, warn, suspend, remove)
public class Report : BaseEntity
{
    public Guid ReporterId { get; private set; }
    public ReportTargetType TargetType { get; private set; }
    public Guid TargetId { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public string? Note { get; private set; }
    public ReportStatus Status { get; private set; } = ReportStatus.Open;
    public Guid? HandledById { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }
    public string? ResolutionNote { get; private set; }

    public ApplicationUser? Reporter { get; private set; }
    public ApplicationUser? HandledBy { get; private set; }

    private Report()
    {
    }

    public Report(
        Guid reporterId,
        ReportTargetType targetType,
        Guid targetId,
        string reason,
        string? note = null,
        DateTime? createdAtUtc = null)
        : base(Guid.NewGuid(), createdAtUtc ?? DateTime.UtcNow)
    {
        if (reporterId == Guid.Empty)
            throw new ArgumentException("Reporter ID is required.", nameof(reporterId));

        if (targetId == Guid.Empty)
            throw new ArgumentException("Target ID is required.", nameof(targetId));

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Report reason is required.", nameof(reason));

        ReporterId = reporterId;
        TargetType = targetType;
        TargetId = targetId;
        Reason = reason.Trim();
        Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        Status = ReportStatus.Open;
    }

    // encapsulation - once resolved na ung report, di na pwedeng i-resolve ulit
    public void Resolve(Guid adminUserId, ReportStatus resolution, DateTime utcNow, string? resolutionNote = null)
    {
        if (adminUserId == Guid.Empty)
            throw new ArgumentException("Admin user ID is required.", nameof(adminUserId));

        if (Status != ReportStatus.Open)
            throw new InvalidOperationException($"Report has already been resolved with status {Status}.");

        if (resolution == ReportStatus.Open)
            throw new ArgumentException("Resolution status cannot be Open.", nameof(resolution));

        HandledById = adminUserId;
        Status = resolution;
        ResolvedAtUtc = EnsureUtc(utcNow);
        ResolutionNote = string.IsNullOrWhiteSpace(resolutionNote) ? null : resolutionNote.Trim();
    }
}
