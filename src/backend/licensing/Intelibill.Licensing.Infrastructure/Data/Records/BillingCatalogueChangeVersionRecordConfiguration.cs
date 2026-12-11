using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingCatalogueChangeVersionRecordConfiguration
    : IEntityTypeConfiguration<BillingCatalogueChangeVersionRecord>
{

    public void Configure(EntityTypeBuilder<BillingCatalogueChangeVersionRecord> builder)
    {
        builder.ToTable("billing_catalogue_change_versions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.DevelopmentFixture);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingCatalogueChangeVersionRecord> builder)
    {
        builder
            .Property(record => record.DevelopmentFixture)
            .HasColumnName("development_fixture")
            .HasColumnType("boolean")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Stamp)
            .HasColumnName("stamp")
            .HasColumnType("uuid")
            .HasDefaultValueSql("gen_random_uuid()")
            .IsRequired(true);
    }
}
