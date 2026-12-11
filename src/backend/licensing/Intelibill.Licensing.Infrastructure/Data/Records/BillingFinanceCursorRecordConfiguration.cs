using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingFinanceCursorRecordConfiguration
    : IEntityTypeConfiguration<BillingFinanceCursorRecord>
{

    public void Configure(EntityTypeBuilder<BillingFinanceCursorRecord> builder)
    {
        builder.ToTable("billing_finance_cursor", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Singleton);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingFinanceCursorRecord> builder)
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
            .HasColumnType("bigint").UseIdentityByDefaultColumn()
            .IsRequired(true);
    }
}
