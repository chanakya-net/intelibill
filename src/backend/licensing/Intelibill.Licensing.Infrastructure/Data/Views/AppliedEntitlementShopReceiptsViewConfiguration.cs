using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class AppliedEntitlementShopReceiptsViewConfiguration : IEntityTypeConfiguration<AppliedEntitlementShopReceiptsView>
{

    public void Configure(EntityTypeBuilder<AppliedEntitlementShopReceiptsView> builder)
    {
        builder.HasNoKey().ToView("applied_entitlement_shop_receipts", "public");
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
        builder
            .Property(row => row.ShopRevision)
            .HasColumnName("shop_revision")
            .HasColumnType("bigint");
        builder
            .Property(row => row.ClosureRevision)
            .HasColumnName("closure_revision")
            .HasColumnType("bigint");
        builder
            .Property(row => row.AppliedAt)
            .HasColumnName("applied_at")
            .HasColumnType("timestamp with time zone");
    }
}
