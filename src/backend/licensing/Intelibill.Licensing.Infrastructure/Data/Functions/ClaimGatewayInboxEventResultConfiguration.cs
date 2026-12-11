using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class ClaimGatewayInboxEventResultConfiguration
    : IEntityTypeConfiguration<ClaimGatewayInboxEventResult>
{

    public void Configure(EntityTypeBuilder<ClaimGatewayInboxEventResult> builder)
    {
        builder.HasNoKey().ToFunction("claim_gateway_inbox_event");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ClaimGatewayInboxEventResult> builder)
    {
        builder
            .Property(row => row.InboxId)
            .HasColumnName("inbox_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text");
        builder
            .Property(row => row.OrderReference)
            .HasColumnName("order_reference")
            .HasColumnType("text");
        builder
            .Property(row => row.PaymentReference)
            .HasColumnName("payment_reference")
            .HasColumnType("text");
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.Candidates)
            .HasColumnName("candidates")
            .HasColumnType("integer");
        builder
            .Property(row => row.Attempts)
            .HasColumnName("attempts")
            .HasColumnType("integer");
    }
}
