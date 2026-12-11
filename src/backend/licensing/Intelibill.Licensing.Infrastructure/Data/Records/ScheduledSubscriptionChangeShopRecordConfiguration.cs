using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ScheduledSubscriptionChangeShopRecordConfiguration
    : IEntityTypeConfiguration<ScheduledSubscriptionChangeShopRecord>
{

    public void Configure(EntityTypeBuilder<ScheduledSubscriptionChangeShopRecord> builder)
    {
        builder.ToTable("scheduled_subscription_change_shops", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.ChangeId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ScheduledSubscriptionChangeShopRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ChangeId)
            .HasColumnName("change_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
