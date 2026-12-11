using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class DueMerchantEntitlementReconciliationResultConfiguration
    : IEntityTypeConfiguration<DueMerchantEntitlementReconciliationResult>
{

    public void Configure(EntityTypeBuilder<DueMerchantEntitlementReconciliationResult> builder)
    {
        builder.HasNoKey().ToFunction("due_merchant_entitlement_reconciliation");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DueMerchantEntitlementReconciliationResult> builder)
    {
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid");
    }
}
