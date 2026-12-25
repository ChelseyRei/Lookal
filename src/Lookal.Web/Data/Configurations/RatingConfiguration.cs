using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lookal.Web.Data.Configurations;

// ef core config pra sa ratings table
public sealed class RatingConfiguration : IEntityTypeConfiguration<Rating>
{
    public void Configure(EntityTypeBuilder<Rating> builder)
    {
        builder.ToTable("Ratings", t =>
        {
            t.HasCheckConstraint("CK_Ratings_Stars_Range", "\"Stars\" >= 1 AND \"Stars\" <= 5");
            t.HasCheckConstraint("CK_Ratings_NoSelfRate", "\"RaterId\" <> \"RateeId\"");
        });

        builder.HasKey(r => r.Id);

        builder.Property(r => r.Stars).IsRequired();
        builder.Property(r => r.Comment).HasMaxLength(300);
        builder.Property(r => r.CreatedAtUtc).IsRequired();

        builder.HasOne(r => r.Request)
            .WithMany(req => req.Ratings)
            .HasForeignKey(r => r.RequestId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(r => r.Rater)
            .WithMany()
            .HasForeignKey(r => r.RaterId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(r => r.Ratee)
            .WithMany()
            .HasForeignKey(r => r.RateeId)
            .OnDelete(DeleteBehavior.Restrict);

        // unique index sa requestid + raterid pra isang beses lng makapag-rate ung bawat user sa isang task
        builder.HasIndex(r => new { r.RequestId, r.RaterId }).IsUnique();
        builder.HasIndex(r => r.RateeId);
    }
}
