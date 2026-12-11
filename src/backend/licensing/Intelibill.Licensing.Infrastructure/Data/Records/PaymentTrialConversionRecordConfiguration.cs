using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentTrialConversionRecordConfiguration
    : IEntityTypeConfiguration<PaymentTrialConversionRecord>
{

    public void Configure(EntityTypeBuilder<PaymentTrialConversionRecord> builder)
    {
        builder.ToTable("payment_trial_conversions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentTrialConversionRecord> builder)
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
            .Property(record => record.TrialTermId)
            .HasColumnName("trial_term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PaidStartsAt)
            .HasColumnName("paid_starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
