using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ManualPaymentReceiptRecordConfiguration
    : IEntityTypeConfiguration<ManualPaymentReceiptRecord>
{

    public void Configure(EntityTypeBuilder<ManualPaymentReceiptRecord> builder)
    {
        builder.ToTable("manual_payment_receipts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReceiptId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ManualPaymentReceiptRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ManualPaymentReceiptRecord> builder)
    {
        builder
            .Property(record => record.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.EvidencePolicyVersion)
            .HasColumnName("evidence_policy_version")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReferenceDigest)
            .HasColumnName("reference_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ProtectedPayload)
            .HasColumnName("protected_payload")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.QuoteRevision)
            .HasColumnName("quote_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.SnapshotHash)
            .HasColumnName("snapshot_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReviewReason)
            .HasColumnName("review_reason")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('MAN'::text)")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ManualPaymentReceiptRecord> builder)
    {
        builder
            .Property(record => record.ReceiptId)
            .HasColumnName("receipt_id")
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
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AdminId)
            .HasColumnName("admin_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ManualPaymentReceiptRecord> builder)
    {
        builder
            .Property(record => record.SessionId)
            .HasColumnName("session_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.MfaVerifiedAt)
            .HasColumnName("mfa_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ReceivedAt)
            .HasColumnName("received_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.VerifiedAt)
            .HasColumnName("verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<ManualPaymentReceiptRecord> builder)
    {
        builder
            .Property(record => record.Currency)
            .HasColumnName("currency")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReceivingAccountId)
            .HasColumnName("receiving_account_id")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
    }
}
