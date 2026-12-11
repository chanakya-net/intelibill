using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundApprovalRecordConfiguration
    : IEntityTypeConfiguration<RefundApprovalRecord>
{

    public void Configure(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        builder.ToTable("refund_approvals", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.ApprovalId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        builder
            .Property(record => record.RemainingBeforePaise)
            .HasColumnName("remaining_before_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.RemainingAfterPaise)
            .HasColumnName("remaining_after_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ReceiptRevision)
            .HasColumnName("receipt_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.Currency)
            .HasColumnName("currency")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ApprovalId)
            .HasColumnName("approval_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ReservationId)
            .HasColumnName("reservation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RefundRequestId)
            .HasColumnName("refund_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        builder
            .Property(record => record.ConfirmationId)
            .HasColumnName("confirmation_id")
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
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PayloadHash)
            .HasColumnName("payload_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        builder
            .Property(record => record.ImpactDigest)
            .HasColumnName("impact_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.AdminId)
            .HasColumnName("admin_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<RefundApprovalRecord> builder)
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
            .Property(record => record.AuthorizedAt)
            .HasColumnName("authorized_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.DecidedAt)
            .HasColumnName("decided_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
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
            .Property(record => record.RefundPolicyVersion)
            .HasColumnName("refund_policy_version")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PaymentAmountPaise)
            .HasColumnName("payment_amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<RefundApprovalRecord> builder)
    {
        builder
            .Property(record => record.RequestedAmountPaise)
            .HasColumnName("requested_amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
    }
}
