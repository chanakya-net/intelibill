using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data.Audit;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class IdentityAuditOutboxConfiguration : IEntityTypeConfiguration<IdentityAuditOutboxEntry>
{
    public void Configure(EntityTypeBuilder<IdentityAuditOutboxEntry> builder)
    {
        builder.ToTable("identity_audit_outbox", table =>
        {
            table.HasCheckConstraint(
                "ck_identity_audit_outbox_payload_bytes",
                $"octet_length(payload) <= {AuditEventWriter.MaxEventBytes}");
        });

        builder.HasKey(entry => entry.Id);

        builder.Property(entry => entry.Id)
            .UseIdentityAlwaysColumn()
            .ValueGeneratedOnAdd();

        builder.Property(entry => entry.UserId)
            .IsRequired();

        builder.Property(entry => entry.EventId)
            .IsRequired();

        builder.Property(entry => entry.OccurredAt)
            .IsRequired();

        builder.Property(entry => entry.Payload)
            .HasColumnType("text")
            .IsRequired();

        builder.HasIndex(entry => new { entry.UserId, entry.Id });
    }
}
