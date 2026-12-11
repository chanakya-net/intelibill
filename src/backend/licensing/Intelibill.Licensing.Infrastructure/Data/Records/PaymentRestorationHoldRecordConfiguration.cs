using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentRestorationHoldRecordConfiguration
    : IEntityTypeConfiguration<PaymentRestorationHoldRecord>
{

    public void Configure(EntityTypeBuilder<PaymentRestorationHoldRecord> builder)
    {
        builder.ToTable("payment_restoration_holds", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentRestorationHoldRecord> builder)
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
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ManualReceiptId)
            .HasColumnName("manual_receipt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.HeldAt)
            .HasColumnName("held_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.AccountRevision)
            .HasColumnName("account_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.Restriction)
            .HasColumnName("restriction")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.UpstreamVerifiedAt)
            .HasColumnName("upstream_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
