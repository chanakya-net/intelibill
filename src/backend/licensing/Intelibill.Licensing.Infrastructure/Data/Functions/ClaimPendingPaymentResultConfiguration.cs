using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class ClaimPendingPaymentResultConfiguration
    : IEntityTypeConfiguration<ClaimPendingPaymentResult>
{

    public void Configure(EntityTypeBuilder<ClaimPendingPaymentResult> builder)
    {
        builder.HasNoKey().ToFunction("claim_pending_payment");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ClaimPendingPaymentResult> builder)
    {
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid");
    }
}
