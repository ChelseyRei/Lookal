using Lookal.Web.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lookal.Web.Data.Configurations;

// ef core config pra sa transactions table (1:1 sa bawat request)
public sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.ToTable("Transactions", t =>
        {
            t.HasCheckConstraint("CK_Transactions_Amount_Min", "\"Amount\" >= 20.00");
        });

        builder.HasKey(t => t.Id);

        builder.Property(t => t.Amount)
            .HasPrecision(10, 2)
            .IsRequired();

        builder.Property(t => t.Method).IsRequired();
        builder.Property(t => t.RequesterConfirmed).IsRequired();
        builder.Property(t => t.HelperConfirmed).IsRequired();
        builder.Property(t => t.CreatedAtUtc).IsRequired();

        // postgresql xmin concurrency token pra iwas lost update pag sabay nagconfirm ng cash si requester at helper
        builder.Property<uint>("xmin")
            .IsRowVersion();

        builder.HasOne(t => t.Request)
            .WithOne(r => r.Transaction)
            .HasForeignKey<Transaction>(t => t.RequestId)
            .OnDelete(DeleteBehavior.Cascade);

        // unique index sa requestid pra sigurado na isang transaction lng kada task
        builder.HasIndex(t => t.RequestId).IsUnique();
    }
}
