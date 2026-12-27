using CatalogService.Infrastructure.Persistence.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CatalogService.Infrastructure.Persistence.Configurations;

internal sealed class OutboxRecordConfiguration : IEntityTypeConfiguration<OutboxRecord>
{
    public void Configure(EntityTypeBuilder<OutboxRecord> builder)
    {
        builder.ToTable("OutboxMessages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).UseIdentityColumn();

        builder.Property(m => m.EventType).IsRequired().HasMaxLength(OutboxRecord.EventTypeMaxLength);
        builder.Property(m => m.Payload).IsRequired();
        builder.Property(m => m.Status).IsRequired().HasMaxLength(OutboxRecord.StatusMaxLength);
        builder.Property(m => m.LastError).HasMaxLength(OutboxRecord.LastErrorMaxLength);
        builder.Property(m => m.TraceParent).HasMaxLength(OutboxRecord.TraceParentMaxLength).IsUnicode(false);
        builder.Property(m => m.TraceState).HasMaxLength(OutboxRecord.TraceStateMaxLength).IsUnicode(false);

        builder.HasIndex(m => m.EventId).IsUnique();

        // The dispatcher reads pending rows in write order; the relay deletes old processed rows.
        builder.HasIndex(m => new { m.Status, m.Id });
    }
}
