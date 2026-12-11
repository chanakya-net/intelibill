using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CheckoutOrderShopRecordConfiguration
    : IEntityTypeConfiguration<CheckoutOrderShopRecord>
{

    public void Configure(EntityTypeBuilder<CheckoutOrderShopRecord> builder)
    {
        builder.ToTable("checkout_order_shops", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CheckoutOrderShopRecord> builder)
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
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopReference)
            .HasColumnName("shop_reference")
            .HasColumnType("character varying(13)")
            .HasMaxLength(13)
            .IsRequired(false);
        builder
            .Property(record => record.City)
            .HasColumnName("city")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(false);
    }
}
