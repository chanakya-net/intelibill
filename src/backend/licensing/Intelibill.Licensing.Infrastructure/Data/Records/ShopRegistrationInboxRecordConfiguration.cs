using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopRegistrationInboxRecordConfiguration
    : IEntityTypeConfiguration<ShopRegistrationInboxRecord>
{

    public void Configure(EntityTypeBuilder<ShopRegistrationInboxRecord> builder)
    {
        builder.ToTable("shop_registration_inbox", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopRegistrationInboxRecord> builder)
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
            .HasMaxLength(64)
            .IsRequired(true);
    }
}
