using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lookal.Web.Data.Configurations;

// ef core config pra sa communities table (hiwalay sa appdbcontext pra malinis)
public sealed class CommunityConfiguration : IEntityTypeConfiguration<Community>
{
    public void Configure(EntityTypeBuilder<Community> builder)
    {
        builder.ToTable("Communities", t =>
        {
            t.HasCheckConstraint("CK_Communities_RadiusKm_Positive", "\"RadiusKm\" > 0");
        });

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Name)
            .HasMaxLength(120)
            .IsRequired();

        builder.Property(c => c.InviteCode)
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(c => c.CenterLat).IsRequired();
        builder.Property(c => c.CenterLng).IsRequired();
        builder.Property(c => c.RadiusKm).IsRequired();
        builder.Property(c => c.IsActive).HasDefaultValue(true).IsRequired();
        builder.Property(c => c.CreatedAtUtc).IsRequired();

        // unique index sa invitecode at name pra wla dalawang community na pareho ung code o name
        builder.HasIndex(c => c.InviteCode).IsUnique();
        builder.HasIndex(c => c.Name).IsUnique();
        builder.HasIndex(c => c.IsActive);
    }
}
