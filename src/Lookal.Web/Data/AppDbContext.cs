using Lookal.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Lookal.Web.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Community> Communities => Set<Community>();
    public DbSet<ErrandRequest> Requests => Set<ErrandRequest>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Rating> Ratings => Set<Rating>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<UserBlock> Blocks => Set<UserBlock>();
    public DbSet<VerificationSubmission> VerificationSubmissions => Set<VerificationSubmission>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Npgsql rejects UTC values for "timestamp without time zone".
        // Storing every DateTime as timestamptz keeps timestamps in UTC.
        configurationBuilder.Properties<DateTime>().HaveColumnType("timestamp with time zone");
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<ApplicationUser>(entity =>
        {
            entity.Property(u => u.FullName).HasMaxLength(100).IsRequired();
            entity.HasIndex(u => u.PhoneNumber).IsUnique();
            entity.HasOne<Community>()
                .WithMany()
                .HasForeignKey(u => u.CommunityId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
