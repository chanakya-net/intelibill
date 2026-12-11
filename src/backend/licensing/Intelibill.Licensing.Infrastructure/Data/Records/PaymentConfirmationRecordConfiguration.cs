using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentConfirmationRecordConfiguration
    : IEntityTypeConfiguration<PaymentConfirmationRecord>
{

    public void Configure(EntityTypeBuilder<PaymentConfirmationRecord> builder)
    {
        builder.ToTable("payment_confirmations", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ConfirmationId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentConfirmationRecord> builder)
    {
        builder
            .Property(record => record.ConfirmationId)
            .HasColumnName("confirmation_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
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
            .Property(record => record.IssuedAt)
            .HasColumnName("issued_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.Facts)
            .HasColumnName("facts")
            .HasColumnType("jsonb")
            .IsRequired(true);
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('RCT'::text)")
            .IsRequired(true);
    }
}
