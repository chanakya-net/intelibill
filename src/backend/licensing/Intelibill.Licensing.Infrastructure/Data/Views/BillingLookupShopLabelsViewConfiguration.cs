using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class BillingLookupShopLabelsViewConfiguration : IEntityTypeConfiguration<BillingLookupShopLabelsView>
{

    public void Configure(EntityTypeBuilder<BillingLookupShopLabelsView> builder)
    {
        builder.HasNoKey().ToView("billing_lookup_shop_labels", "public");
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.Name)
            .HasColumnName("name")
            .HasColumnType("text");
        builder
            .Property(row => row.Reference)
            .HasColumnName("reference")
            .HasColumnType("text");
        builder
            .Property(row => row.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid");
    }
}
