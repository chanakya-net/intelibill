using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class UnmatchedPaymentRecordConfiguration
    : IEntityTypeConfiguration<UnmatchedPaymentRecord>
{

    public void Configure(EntityTypeBuilder<UnmatchedPaymentRecord> builder)
    {
        builder.ToTable("unmatched_payments", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.CaseId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<UnmatchedPaymentRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<UnmatchedPaymentRecord> builder)
    {
        builder
            .Property(record => record.ReceivingAccountId)
            .HasColumnName("receiving_account_id")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderOrderReference)
            .HasColumnName("provider_order_reference")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.ProviderPaymentReference)
            .HasColumnName("provider_payment_reference")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.ObservedAt)
            .HasColumnName("observed_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.CapturedAt)
            .HasColumnName("captured_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<UnmatchedPaymentRecord> builder)
    {
        builder
            .Property(record => record.CaseId)
            .HasColumnName("case_id")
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
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<UnmatchedPaymentRecord> builder)
    {
        builder
            .Property(record => record.InboxId)
            .HasColumnName("inbox_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.Classification)
            .HasColumnName("classification")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedAmountPaise)
            .HasColumnName("expected_amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedCurrency)
            .HasColumnName("expected_currency")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ObservedAmountPaise)
            .HasColumnName("observed_amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<UnmatchedPaymentRecord> builder)
    {
        builder
            .Property(record => record.ObservedCurrency)
            .HasColumnName("observed_currency")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
