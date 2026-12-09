using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AuditLog.Api.Data;

/// <summary>
/// 
/// </summary>
public class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var e = modelBuilder.Entity<AuditEvent>();

        e.ToTable("audit_events");
        e.HasKey(x => x.Sequence);

        // Sequence is assigned by our write service (last + 1), not by the database.
        e.Property(x => x.Sequence).HasColumnName("sequence").ValueGeneratedNever();
        e.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        e.Property(x => x.EventType).HasColumnName("event_type");
        e.Property(x => x.ActorId).HasColumnName("actor_id");
        e.Property(x => x.ResourceType).HasColumnName("resource_type");
        e.Property(x => x.ResourceId).HasColumnName("resource_id");
        e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
        e.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        e.Property(x => x.ContentHash).HasColumnName("content_hash").HasMaxLength(64);
        e.Property(x => x.PreviousHash).HasColumnName("previous_hash").HasMaxLength(64);
        e.Property(x => x.RecordHash).HasColumnName("record_hash").HasMaxLength(64);

        // Duplicate protection: one idempotency key = one record.
        e.HasIndex(x => x.IdempotencyKey).IsUnique();
    }
}
