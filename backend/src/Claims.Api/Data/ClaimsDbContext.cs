using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Claims.Domain;
using Microsoft.EntityFrameworkCore;

namespace Claims.Api.Data;

public class ClaimsDbContext(DbContextOptions<ClaimsDbContext> options) : DbContext(options)
{
    // Each DbSet = one table
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Policy> Policies => Set<Policy>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<ClaimActivity> ClaimActivities => Set<ClaimActivity>();
    public DbSet<InformationRequest> InformationRequests => Set<InformationRequest>();

        /// <summary>SQLite stores no time zone. Everything we write is UTC, so mark it UTC when reading back.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        b.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Role).HasConversion<string>();
        });

        b.Entity<Policy>(e =>
        {
            e.HasIndex(x => x.PolicyNumber).IsUnique();
            e.Property(x => x.ProductType).HasConversion<string>();
        });

        b.Entity<Claim>(e =>
        {
            // Indexes: unique rules + faster lookups
            e.HasIndex(x => x.ClaimNumber).IsUnique();
            e.HasIndex(x => new { x.ClaimantId, x.SubmissionKey }).IsUnique(); // idempotency
            e.HasIndex(x => new { x.Market, x.Status });                       // staff work queue
            e.HasIndex(x => x.AssignedHandlerId);                               // "my claims"

            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.Type).HasConversion<string>();

            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Version).IsConcurrencyToken();

            // Computed / in-memory only - not columns
            e.Ignore(x => x.PendingEvents);
            e.Ignore(x => x.IsOpen);

            // One claim -> many activities / information requests
            e.HasMany(x => x.Activities).WithOne().HasForeignKey(a => a.ClaimId);
            e.HasMany(x => x.InformationRequests).WithOne().HasForeignKey(r => r.ClaimId);
        });

        b.Entity<InformationRequest>(e =>
        {
            e.Ignore(x => x.IsOpen);
            e.Property(x => x.Id).ValueGeneratedNever();
        });
    }
}

public class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v,                                          // writing: store as-is (already UTC)
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc)); // reading: stamp it as UTC