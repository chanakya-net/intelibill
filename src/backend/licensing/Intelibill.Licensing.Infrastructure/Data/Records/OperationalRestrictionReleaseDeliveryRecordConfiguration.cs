using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalRestrictionReleaseDeliveryRecordConfiguration
    : IEntityTypeConfiguration<OperationalRestrictionReleaseDeliveryRecord>
{

    public void Configure(EntityTypeBuilder<OperationalRestrictionReleaseDeliveryRecord> builder)
    {
        builder.ToTable(
                "operational_restriction_release_deliveries",
                table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.ReleaseId, record.ShopId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalRestrictionReleaseDeliveryRecord> builder)
    {
        builder
            .Property(record => record.ReleaseId)
            .HasColumnName("release_id")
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
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
