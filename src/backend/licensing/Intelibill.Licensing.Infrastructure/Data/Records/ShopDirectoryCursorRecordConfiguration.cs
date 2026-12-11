using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ShopDirectoryCursorRecordConfiguration
    : IEntityTypeConfiguration<ShopDirectoryCursorRecord>
{

    public void Configure(EntityTypeBuilder<ShopDirectoryCursorRecord> builder)
    {
        builder.ToTable("shop_directory_cursor", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Singleton);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopDirectoryCursorRecord> builder)
    {
        builder
            .Property(record => record.Singleton)
            .HasColumnName("singleton")
            .HasColumnType("boolean")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
    }
}
