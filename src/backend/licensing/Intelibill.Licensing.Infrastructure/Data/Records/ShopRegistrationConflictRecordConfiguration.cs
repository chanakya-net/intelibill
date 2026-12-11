using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopRegistrationConflictRecordConfiguration
    : IEntityTypeConfiguration<ShopRegistrationConflictRecord>
{

    public void Configure(EntityTypeBuilder<ShopRegistrationConflictRecord> builder)
    {
        builder.ToTable("shop_registration_conflicts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.EventId, record.Digest });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopRegistrationConflictRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.Digest)
            .HasColumnName("digest")
            .HasColumnType("character varying(64)")
            .ValueGeneratedNever()
            .HasMaxLength(64)
            .IsRequired(true);
        builder
            .Property(record => record.ReceivedAt)
            .HasColumnName("received_at")
            .HasColumnType("timestamp with time zone")
            .HasDefaultValueSql("clock_timestamp()")
            .IsRequired(true);
    }
}
