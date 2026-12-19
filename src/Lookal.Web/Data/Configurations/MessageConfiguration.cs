using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lookal.Web.Data.Configurations;

// ef core config pra sa messages table ng task chat
public sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        builder.ToTable("Messages");

        builder.HasKey(m => m.Id);

        builder.Property(m => m.Body)
            .HasMaxLength(2000)
            .IsRequired();

        builder.Property(m => m.SentAtUtc).IsRequired();
        builder.Property(m => m.CreatedAtUtc).IsRequired();

        builder.HasOne(m => m.Request)
            .WithMany(r => r.Messages)
            .HasForeignKey(m => m.RequestId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(m => m.Sender)
            .WithMany()
            .HasForeignKey(m => m.SenderId)
            .OnDelete(DeleteBehavior.Restrict);

        // index sa requestid + sentatutc pra mabilis ma-sort ung chat messages nang sunod-sunod
        builder.HasIndex(m => new { m.RequestId, m.SentAtUtc });
    }
}
