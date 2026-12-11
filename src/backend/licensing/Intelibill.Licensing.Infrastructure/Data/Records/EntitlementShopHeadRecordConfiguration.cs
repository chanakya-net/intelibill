using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementShopHeadRecordConfiguration
    : IEntityTypeConfiguration<EntitlementShopHeadRecord>
{

    public void Configure(EntityTypeBuilder<EntitlementShopHeadRecord> builder)
    {
        builder.ToTable("entitlement_shop_heads", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ShopId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<EntitlementShopHeadRecord> builder)
    {
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.NextVerificationAt)
            .HasColumnName("next_verification_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
