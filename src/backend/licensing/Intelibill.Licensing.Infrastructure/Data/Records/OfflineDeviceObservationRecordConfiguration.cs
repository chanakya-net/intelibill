using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OfflineDeviceObservationRecordConfiguration
    : IEntityTypeConfiguration<OfflineDeviceObservationRecord>
{

    public void Configure(EntityTypeBuilder<OfflineDeviceObservationRecord> builder)
    {
        builder.ToTable("offline_device_observations", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OfflineDeviceObservationRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<OfflineDeviceObservationRecord> builder)
    {
        builder
            .Property(record => record.ShopRevision)
            .HasColumnName("shop_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.AuthorityVerifiedAt)
            .HasColumnName("authority_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<OfflineDeviceObservationRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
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
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.DeviceRef)
            .HasColumnName("device_ref")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<OfflineDeviceObservationRecord> builder)
    {
        builder
            .Property(record => record.Observation)
            .HasColumnName("observation")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ObservedAt)
            .HasColumnName("observed_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PermitId)
            .HasColumnName("permit_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.NotBefore)
            .HasColumnName("not_before")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.ValidUntil)
            .HasColumnName("valid_until")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<OfflineDeviceObservationRecord> builder)
    {
        builder
            .Property(record => record.PermitLimit)
            .HasColumnName("permit_limit")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.AccountRevision)
            .HasColumnName("account_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
    }
}
