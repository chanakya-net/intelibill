using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentFulfilmentShopRecordConfiguration
    : IEntityTypeConfiguration<PaymentFulfilmentShopRecord>
{

    public void Configure(EntityTypeBuilder<PaymentFulfilmentShopRecord> builder)
    {
        builder.ToTable("payment_fulfilment_shops", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentFulfilmentShopRecord> builder)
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
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.CoverageFrom)
            .HasColumnName("coverage_from")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.SlotAssignmentId)
            .HasColumnName("slot_assignment_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ReplacementId)
            .HasColumnName("replacement_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }
}
