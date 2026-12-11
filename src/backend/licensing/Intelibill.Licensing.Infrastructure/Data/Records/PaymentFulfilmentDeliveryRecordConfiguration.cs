using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentFulfilmentDeliveryRecordConfiguration
    : IEntityTypeConfiguration<PaymentFulfilmentDeliveryRecord>
{

    public void Configure(EntityTypeBuilder<PaymentFulfilmentDeliveryRecord> builder)
    {
        builder.ToTable("payment_fulfilment_deliveries", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentFulfilmentDeliveryRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopRevision)
            .HasColumnName("shop_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
    }
}
