using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class PendingShopEnforcementActivationsResultConfiguration
    : IEntityTypeConfiguration<PendingShopEnforcementActivationsResult>
{

    public void Configure(EntityTypeBuilder<PendingShopEnforcementActivationsResult> builder)
    {
        builder.HasNoKey().ToFunction("pending_shop_enforcement_activations");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PendingShopEnforcementActivationsResult> builder)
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
