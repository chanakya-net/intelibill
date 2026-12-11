using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalRestrictionDeliveryRecordConfiguration
    : IEntityTypeConfiguration<OperationalRestrictionDeliveryRecord>
{

    public void Configure(EntityTypeBuilder<OperationalRestrictionDeliveryRecord> builder)
    {
        builder.ToTable("operational_restriction_deliveries", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.RestrictionId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalRestrictionDeliveryRecord> builder)
    {
        builder
            .Property(record => record.RestrictionId)
            .HasColumnName("restriction_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
