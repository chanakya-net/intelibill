using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundRequestRecordConfiguration
    : IEntityTypeConfiguration<RefundRequestRecord>
{

    public void Configure(EntityTypeBuilder<RefundRequestRecord> builder)
    {
        builder.ToTable("refund_requests", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.RefundRequestId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundRequestRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<RefundRequestRecord> builder)
    {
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
            .Property(record => record.PaymentAmountPaise)
            .HasColumnName("payment_amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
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
        builder
            .Property(record => record.RequestedAt)
            .HasColumnName("requested_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('REF'::text)")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<RefundRequestRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.RefundRequestId)
            .HasColumnName("refund_request_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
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
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<RefundRequestRecord> builder)
    {
        builder
            .Property(record => record.ManualReceiptId)
            .HasColumnName("manual_receipt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<RefundRequestRecord> builder)
    {
        builder
            .Property(record => record.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
