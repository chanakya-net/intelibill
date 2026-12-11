using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class DueEntitlementVerificationResultConfiguration
    : IEntityTypeConfiguration<DueEntitlementVerificationResult>
{

    public void Configure(EntityTypeBuilder<DueEntitlementVerificationResult> builder)
    {
        builder.HasNoKey().ToFunction("due_entitlement_verification");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DueEntitlementVerificationResult> builder)
    {
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
    }
}
