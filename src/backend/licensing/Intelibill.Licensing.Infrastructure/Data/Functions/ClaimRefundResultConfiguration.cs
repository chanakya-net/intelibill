using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class ClaimRefundResultConfiguration
    : IEntityTypeConfiguration<ClaimRefundResult>
{

    public void Configure(EntityTypeBuilder<ClaimRefundResult> builder)
    {
        builder.HasNoKey().ToFunction("claim_refund");
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ClaimRefundResult> builder)
    {
        builder
            .Property(row => row.ReservationId)
            .HasColumnName("reservation_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("text");
        builder
            .Property(row => row.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("text");
        builder
            .Property(row => row.Environment)
            .HasColumnName("environment")
            .HasColumnType("text");
        builder
            .Property(row => row.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("text");
        builder
            .Property(row => row.PaymentReference)
            .HasColumnName("payment_reference")
            .HasColumnType("text");
        builder
            .Property(row => row.OrderReference)
            .HasColumnName("order_reference")
            .HasColumnType("text");
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ClaimRefundResult> builder)
    {
        builder
            .Property(row => row.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint");
        builder
            .Property(row => row.PaymentAmountPaise)
            .HasColumnName("payment_amount_paise")
            .HasColumnType("bigint");
        builder
            .Property(row => row.Currency)
            .HasColumnName("currency")
            .HasColumnType("text");
        builder
            .Property(row => row.Sent)
            .HasColumnName("sent")
            .HasColumnType("boolean");
        builder
            .Property(row => row.RefundReference)
            .HasColumnName("refund_reference")
            .HasColumnType("text");
        builder
            .Property(row => row.CandidateReference)
            .HasColumnName("candidate_reference")
            .HasColumnType("text");
    }
}
