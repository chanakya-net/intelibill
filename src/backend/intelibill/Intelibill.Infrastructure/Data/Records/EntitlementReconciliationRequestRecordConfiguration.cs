using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class EntitlementReconciliationRequestRecordConfiguration
    : IEntityTypeConfiguration<EntitlementReconciliationRequestRecord>
{

    public void Configure(EntityTypeBuilder<EntitlementReconciliationRequestRecord> builder)
    {
        builder.ToTable("entitlement_reconciliation_requests", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ShopId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<EntitlementReconciliationRequestRecord> builder)
    {
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.NextCheckAt)
            .HasColumnName("next_check_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.LastQueuedAt)
            .HasColumnName("last_queued_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
