using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AuditLog.Api.Data;

/// <summary>
/// 
/// </summary>
public class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<ChainHead> ChainHeads => Set<ChainHead>();

    public DbSet<SensitiveValue> SensitiveValues => Set<SensitiveValue>();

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
        e.Property(x => x.ArchivedAt).HasColumnName("archived_at").HasColumnType("timestamptz");
        // Duplicate protection: one idempotency key = one record.
        e.HasIndex(x => x.IdempotencyKey).IsUnique();

        var h = modelBuilder.Entity<ChainHead>();

        // The check constraint plus the primary key mean that the table can hold one row at most.
        h.ToTable("chain_head", t => t.HasCheckConstraint("CK_chain_head_single_row", "id = 1"));
        h.HasKey(x => x.Id);
        h.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        h.Property(x => x.Hash).HasColumnName("hash").HasMaxLength(64);

        var s = modelBuilder.Entity<SensitiveValue>();

        s.ToTable("sensitive_values");
        s.HasKey(x => new { x.Sequence, x.FieldPath });
        s.Property(x => x.Sequence).HasColumnName("sequence");
        s.Property(x => x.FieldPath).HasColumnName("field_path");
        s.Property(x => x.Value).HasColumnName("value");
        s.Property(x => x.RedactedAt).HasColumnName("redacted_at").HasColumnType("timestamptz");
    }
}
