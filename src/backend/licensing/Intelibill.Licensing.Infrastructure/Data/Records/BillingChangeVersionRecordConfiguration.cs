using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingChangeVersionRecordConfiguration
    : IEntityTypeConfiguration<BillingChangeVersionRecord>
{

    public void Configure(EntityTypeBuilder<BillingChangeVersionRecord> builder)
    {
        builder.ToTable("billing_change_versions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OwnerOnly });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingChangeVersionRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OwnerOnly)
            .HasColumnName("owner_only")
            .HasColumnType("boolean")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Stamp)
            .HasColumnName("stamp")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
