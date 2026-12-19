namespace Lookal.Web.Models;

// inheritance + encapsulation - nagmamana sa baseentity, model to ng id + selfie submission ng helper
// naka private set lahat ng status at review fields pra dadaan lng sa approve() at reject()
public class VerificationSubmission : BaseEntity
{
    public Guid UserId { get; private set; }
    public string IdPhotoPath { get; private set; } = string.Empty;
    public string SelfiePath { get; private set; } = string.Empty;
    public VerificationStatus Status { get; private set; } = VerificationStatus.Pending;
    public Guid? ReviewedById { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }
    public string? RejectionReason { get; private set; }

    public ApplicationUser? User { get; private set; }
    public ApplicationUser? ReviewedBy { get; private set; }

    private VerificationSubmission()
    {
    }

    public VerificationSubmission(
        Guid userId,
        string idPhotoPath,
        string selfiePath,
        DateTime? createdAtUtc = null)
        : base(Guid.NewGuid(), createdAtUtc ?? DateTime.UtcNow)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("User ID is required.", nameof(userId));

        if (string.IsNullOrWhiteSpace(idPhotoPath))
            throw new ArgumentException("ID photo path is required.", nameof(idPhotoPath));

        if (string.IsNullOrWhiteSpace(selfiePath))
            throw new ArgumentException("Selfie path is required.", nameof(selfiePath));

        UserId = userId;
        IdPhotoPath = idPhotoPath.Trim();
        SelfiePath = selfiePath.Trim();
        Status = VerificationStatus.Pending;
    }

    // encapsulation - admin approval, pwede lng pag pending pa ung submission
    public void Approve(Guid adminUserId, DateTime utcNow)
    {
        if (adminUserId == Guid.Empty)
            throw new ArgumentException("Admin user ID is required.", nameof(adminUserId));

        if (Status != VerificationStatus.Pending)
            throw new InvalidOperationException($"Cannot approve submission with status {Status}.");

        Status = VerificationStatus.Verified;
        ReviewedById = adminUserId;
        ReviewedAtUtc = EnsureUtc(utcNow);
        RejectionReason = null;
    }

    // encapsulation - admin rejection, kailangan may reason pra alam ng user bakit na-reject
    public void Reject(Guid adminUserId, string reason, DateTime utcNow)
    {
        if (adminUserId == Guid.Empty)
            throw new ArgumentException("Admin user ID is required.", nameof(adminUserId));

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Rejection reason is required.", nameof(reason));

        if (Status != VerificationStatus.Pending)
            throw new InvalidOperationException($"Cannot reject submission with status {Status}.");

        Status = VerificationStatus.Rejected;
        ReviewedById = adminUserId;
        ReviewedAtUtc = EnsureUtc(utcNow);
        RejectionReason = reason.Trim();
    }
}
