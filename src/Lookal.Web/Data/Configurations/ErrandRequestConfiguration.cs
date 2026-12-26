using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lookal.Web.Data.Configurations;

// srp - hiwalay ung schema rules at indexes ng requests table sa domain model at appdbcontext
public sealed class ErrandRequestConfiguration : IEntityTypeConfiguration<ErrandRequest>
{
    public void Configure(EntityTypeBuilder<ErrandRequest> builder)
    {
        builder.ToTable("Requests", t =>
        {
            t.HasCheckConstraint("CK_Requests_Fee_Min", "\"Fee\" >= 20.00");
            t.HasCheckConstraint("CK_Requests_ItemBudget_NonNegative", "\"ItemBudget\" IS NULL OR \"ItemBudget\" >= 0");
            t.HasCheckConstraint("CK_Requests_NoSelfHelper", "\"HelperId\" IS NULL OR \"HelperId\" <> \"RequesterId\"");
        });

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Title)
            .HasMaxLength(150)
            .IsRequired();

        builder.Property(r => r.Description)
            .HasMaxLength(2000)
            .IsRequired();

        builder.Property(r => r.ExactAddress)
            .HasMaxLength(300);

        builder.Property(r => r.Category).IsRequired();
        builder.Property(r => r.Status).IsRequired();

        builder.Property(r => r.Lat).IsRequired();
        builder.Property(r => r.Lng).IsRequired();

        builder.Property(r => r.Fee)
            .HasPrecision(10, 2)
            .IsRequired();

        builder.Property(r => r.ItemBudget)
            .HasPrecision(10, 2);

        builder.Property(r => r.DeadlineUtc).IsRequired();
        builder.Property(r => r.CreatedAtUtc).IsRequired();

        // postgresql xmin concurrency token - ginagamit pra sa optimistic concurrency
        // pag dalawang helper nag-accept nang sabay sa iisang open request, isa lng ung makakapasok at magtthrow ung pangalawa
        builder.Property<uint>("xmin")
            .IsRowVersion();

        // naka restrict ung delete pra di aksidenteng mabura ung history ng requests pag nagdelete ng user/community
        builder.HasOne(r => r.Requester)
            .WithMany()
            .HasForeignKey(r => r.RequesterId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Helper)
            .WithMany()
            .HasForeignKey(r => r.HelperId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Community)
            .WithMany(c => c.Requests)
            .HasForeignKey(r => r.CommunityId)
            .OnDelete(DeleteBehavior.Restrict);

        // composite indexes pra mabilis ung community feed, active task count ng helper, at background timeout queries
        builder.HasIndex(r => new { r.CommunityId, r.Status, r.DeadlineUtc });
        builder.HasIndex(r => new { r.HelperId, r.Status });
        builder.HasIndex(r => new { r.RequesterId, r.Status });
        builder.HasIndex(r => new { r.Status, r.AcceptedAtUtc });
        builder.HasIndex(r => new { r.Status, r.DeliveredAtUtc });
    }
}
