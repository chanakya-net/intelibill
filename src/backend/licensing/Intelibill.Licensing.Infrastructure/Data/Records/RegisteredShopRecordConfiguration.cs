using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RegisteredShopRecordConfiguration
    : IEntityTypeConfiguration<RegisteredShopRecord>
{

    public void Configure(EntityTypeBuilder<RegisteredShopRecord> builder)
    {
        builder.ToTable("registered_shops", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ShopId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RegisteredShopRecord> builder)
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
            .Property(record => record.Name)
            .HasColumnName("name")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.City)
            .HasColumnName("city")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.NormalizedName)
            .HasColumnName("normalized_name")
            .HasColumnType("text")
            .IsRequired(false);
    }
}
