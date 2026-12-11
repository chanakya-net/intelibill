using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundAttemptRecordConfiguration
    : IEntityTypeConfiguration<RefundAttemptRecord>
{

    public void Configure(EntityTypeBuilder<RefundAttemptRecord> builder)
    {
        builder.ToTable("refund_attempts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReservationId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundAttemptRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<RefundAttemptRecord> builder)
    {
        builder
            .Property(record => record.OrderReference)
            .HasColumnName("order_reference")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PaymentReference)
            .HasColumnName("payment_reference")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Affiliations)
            .HasColumnName("affiliations")
            .HasColumnType("jsonb")
            .IsRequired(true);
        builder
            .Property(record => record.Predecessor)
            .HasColumnName("predecessor")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.CapacityRevision)
            .HasColumnName("capacity_revision")
            .HasColumnType("bigint")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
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
            .Property(record => record.PaymentAmountPaise)
            .HasColumnName("payment_amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<RefundAttemptRecord> builder)
    {
        builder
            .Property(record => record.ReservationId)
            .HasColumnName("reservation_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ApprovalId)
            .HasColumnName("approval_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.DecisionId)
            .HasColumnName("decision_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RefundRequestId)
            .HasColumnName("refund_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<RefundAttemptRecord> builder)
    {
        builder
            .Property(record => record.ConfirmationId)
            .HasColumnName("confirmation_id")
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
            .IsRequired(true);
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

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<RefundAttemptRecord> builder)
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
    }
}
