using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lookal.Web.Data.Configurations;

// ef core config pra sa reports table ng moderation queue
public sealed class ReportConfiguration : IEntityTypeConfiguration<Report>
{
    public void Configure(EntityTypeBuilder<Report> builder)
    {
        builder.ToTable("Reports");

        builder.HasKey(r => r.Id);

        builder.Property(r => r.TargetType).IsRequired();
        builder.Property(r => r.TargetId).IsRequired();

        builder.Property(r => r.Reason)
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(r => r.Note)
            .HasMaxLength(2000);

        builder.Property(r => r.ResolutionNote)
            .HasMaxLength(1000);

        builder.Property(r => r.Status).IsRequired();
        builder.Property(r => r.CreatedAtUtc).IsRequired();

        builder.HasOne(r => r.Reporter)
            .WithMany()
            .HasForeignKey(r => r.ReporterId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.HandledBy)
            .WithMany()
            .HasForeignKey(r => r.HandledById)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.Status, r.CreatedAtUtc });
        builder.HasIndex(r => new { r.TargetType, r.TargetId });

        // partial unique index pra di magkadoble ung open report mula sa iisang reporter sa parehong target
        builder.HasIndex(r => new { r.ReporterId, r.TargetType, r.TargetId })
            .IsUnique()
            .HasFilter("\"Status\" = 0");
    }
}
