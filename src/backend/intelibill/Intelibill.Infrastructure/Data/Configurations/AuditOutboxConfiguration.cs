using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class AuditOutboxConfiguration : IEntityTypeConfiguration<AuditOutboxEntry>
{
    public void Configure(EntityTypeBuilder<AuditOutboxEntry> builder)
    {
        builder.ToTable("audit_outbox", table =>
        {
            table.HasCheckConstraint(
                "ck_audit_outbox_payload_bytes",
                $"octet_length(payload) <= {AuditEventWriter.MaxEventBytes}");
        });

        builder.HasKey(entry => new { entry.ShopId, entry.Id });

        builder.Property(entry => entry.Id)
            .UseIdentityAlwaysColumn()
            .ValueGeneratedOnAdd();

        builder.Property(entry => entry.EventId)
            .IsRequired();

        builder.Property(entry => entry.ShopId)
            .IsRequired();

        builder.Property(entry => entry.OccurredAt)
            .IsRequired();

        builder.Property(entry => entry.Payload)
            .HasColumnType("text")
            .IsRequired();
    }
}
