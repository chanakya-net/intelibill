using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ShopRegistrationRecordConfiguration
    : IEntityTypeConfiguration<ShopRegistrationRecord>
{

    public void Configure(EntityTypeBuilder<ShopRegistrationRecord> builder)
    {
        builder.ToTable("shop_registrations", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ShopId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopRegistrationRecord> builder)
    {
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopReference)
            .HasColumnName("shop_reference")
            .HasColumnType("character varying(13)")
            .HasMaxLength(13)
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.AckRevision)
            .HasColumnName("ack_revision")
            .HasColumnType("bigint")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
            .IsRequired(true);
    }
}
