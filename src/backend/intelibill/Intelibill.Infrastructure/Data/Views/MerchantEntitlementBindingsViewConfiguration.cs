using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Views;

internal sealed class MerchantEntitlementBindingsViewConfiguration : IEntityTypeConfiguration<MerchantEntitlementBindingsView>
{

    public void Configure(EntityTypeBuilder<MerchantEntitlementBindingsView> builder)
    {
        builder.HasNoKey().ToView("merchant_entitlement_bindings", "public");
        builder
            .Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.Kind)
            .HasColumnName("kind")
            .HasColumnType("text");
    }
}
