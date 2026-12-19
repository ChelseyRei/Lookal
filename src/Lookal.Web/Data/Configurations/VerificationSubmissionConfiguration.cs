using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lookal.Web.Data.Configurations;

// ef core fluent api config pra sa verificationsubmissions table (private id/selfie paths ng helpers)
public sealed class VerificationSubmissionConfiguration : IEntityTypeConfiguration<VerificationSubmission>
{
    public void Configure(EntityTypeBuilder<VerificationSubmission> builder)
    {
        builder.ToTable("VerificationSubmissions");

        builder.HasKey(v => v.Id);

        builder.Property(v => v.IdPhotoPath)
            .HasMaxLength(500)
            .IsRequired();

        builder.Property(v => v.SelfiePath)
            .HasMaxLength(500)
            .IsRequired();

        builder.Property(v => v.Status).IsRequired();

        builder.Property(v => v.RejectionReason)
            .HasMaxLength(500);

        builder.Property(v => v.CreatedAtUtc).IsRequired();

        builder.HasOne(v => v.User)
            .WithMany()
            .HasForeignKey(v => v.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(v => v.ReviewedBy)
            .WithMany()
            .HasForeignKey(v => v.ReviewedById)
            .OnDelete(DeleteBehavior.Restrict);

        // index pra mabilis makuha ng admin ung mga pending verification submissions
        builder.HasIndex(v => new { v.Status, v.CreatedAtUtc });
        builder.HasIndex(v => v.UserId);
    }
}
