using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lookal.Web.Data.Configurations;

// ef core config pra sa blocks table
public sealed class UserBlockConfiguration : IEntityTypeConfiguration<UserBlock>
{
    public void Configure(EntityTypeBuilder<UserBlock> builder)
    {
        builder.ToTable("Blocks", t =>
        {
            t.HasCheckConstraint("CK_Blocks_NoSelfBlock", "\"BlockerId\" <> \"BlockedId\"");
        });

        // composite primary key (blockerid + blockedid) pra di madoble ung block record ng dalawang user
        builder.HasKey(b => new { b.BlockerId, b.BlockedId });

        builder.Property(b => b.CreatedAtUtc).IsRequired();

        builder.HasOne(b => b.Blocker)
            .WithMany()
            .HasForeignKey(b => b.BlockerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(b => b.Blocked)
            .WithMany()
            .HasForeignKey(b => b.BlockedId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(b => b.BlockedId);
    }
}
