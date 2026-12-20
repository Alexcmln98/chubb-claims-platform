using System.Text.Json;
using System.Text.Json.Serialization;
using Claims.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Claims.Api.Data;

/// <summary>Transactional outbox row - written in the SAME transaction as the claim change.</summary>
public class OutboxMessage
{
    public long Id { get; set; }
    public Guid EventId { get; set; }
    public string Topic { get; set; } = "";
    public string Key { get; set; } = "";       // ClaimId - keeps one claim's events in order
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "";   // the event as JSON
    public DateTime CreatedAt { get; set; }
    public DateTime? PublishedAt { get; set; }  // null = not sent yet
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}

/// <summary>In-app notification, produced by the event consumer.</summary>
public class Notification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid ClaimId { get; set; }
    public string ClaimNumber { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? ReadAt { get; set; }
}

/// <summary>Consumer de-duplication: events can arrive twice, so remember which ones we've handled.</summary>
public class ProcessedEvent
{
    public Guid EventId { get; set; }
    public string Consumer { get; set; } = "";
    public DateTime ProcessedAt { get; set; }
}

public class ClaimsDbContext(DbContextOptions<ClaimsDbContext> options) : DbContext(options)
{
    public const string ClaimsTopic = "claims.events";

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Policy> Policies => Set<Policy>();
    public DbSet<Claim> Claims => Set<Claim>();
    public DbSet<ClaimActivity> ClaimActivities => Set<ClaimActivity>();
    public DbSet<InformationRequest> InformationRequests => Set<InformationRequest>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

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
            e.HasIndex(x => x.ClaimNumber).IsUnique();
            e.HasIndex(x => new { x.ClaimantId, x.SubmissionKey }).IsUnique();
            e.HasIndex(x => new { x.Market, x.Status });
            e.HasIndex(x => x.AssignedHandlerId);
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.Type).HasConversion<string>();
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Ignore(x => x.PendingEvents);
            e.Ignore(x => x.IsOpen);
            e.HasMany(x => x.Activities).WithOne().HasForeignKey(a => a.ClaimId);
            e.HasMany(x => x.InformationRequests).WithOne().HasForeignKey(r => r.ClaimId);
        });

        b.Entity<InformationRequest>(e =>
        {
            e.Ignore(x => x.IsOpen);
            e.Property(x => x.Id).ValueGeneratedNever();
        });

        b.Entity<OutboxMessage>(e => e.HasIndex(x => x.PublishedAt));             // fast "find unpublished"
        b.Entity<Notification>(e => e.HasIndex(x => new { x.UserId, x.CreatedAt }));
        b.Entity<ProcessedEvent>(e => e.HasKey(x => new { x.EventId, x.Consumer })); // composite key = dedupe
    }

    /// <summary>
    /// THE OUTBOX: before saving, turn each Claim's pending events into OutboxMessage rows.
    /// They're inserted in the same SQL transaction as the claim change - all or nothing.
    /// </summary>
    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var claims = ChangeTracker.Entries<Claim>().Select(e => e.Entity)
            .Where(c => c.PendingEvents.Count > 0).ToList();

        foreach (var claim in claims)
        foreach (var ev in claim.PendingEvents)
        {
            Outbox.Add(new OutboxMessage
            {
                EventId = ev.EventId,
                Topic = ClaimsTopic,
                Key = ev.ClaimId.ToString(),
                Type = ev.Type,
                Payload = JsonSerializer.Serialize(ev, JsonDefaults.Options),
                CreatedAt = ev.OccurredAt,
            });
        }

        var result = await base.SaveChangesAsync(ct);   // ONE transaction: claim + activities + outbox rows
        claims.ForEach(c => c.ClearEvents());           // only clear after a successful save
        return result;
    }
}

public class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v,
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };
}