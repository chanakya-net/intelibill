using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class AuditOutboxPendingShopsResultConfiguration
    : IEntityTypeConfiguration<AuditOutboxPendingShopsResult>
{

    public void Configure(EntityTypeBuilder<AuditOutboxPendingShopsResult> builder)
    {
        builder.HasNoKey().ToFunction("audit_outbox_pending_shops");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<AuditOutboxPendingShopsResult> builder)
    {
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.OldestOccurredAt)
            .HasColumnName("oldest_occurred_at")
            .HasColumnType("timestamp with time zone");
    }
}
