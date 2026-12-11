using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopAffiliationDeliveryUseRecordConfiguration
    : IEntityTypeConfiguration<ShopAffiliationDeliveryUseRecord>
{

    public void Configure(EntityTypeBuilder<ShopAffiliationDeliveryUseRecord> builder)
    {
        builder.ToTable("shop_affiliation_delivery_uses", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReplayId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopAffiliationDeliveryUseRecord> builder)
    {
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
