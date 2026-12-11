using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopAffiliationDeliveryReceiptRecordConfiguration
    : IEntityTypeConfiguration<ShopAffiliationDeliveryReceiptRecord>
{

    public void Configure(EntityTypeBuilder<ShopAffiliationDeliveryReceiptRecord> builder)
    {
        builder.ToTable("shop_affiliation_delivery_receipts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopAffiliationDeliveryReceiptRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
