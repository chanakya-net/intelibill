using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentRefundControlRecordConfiguration
    : IEntityTypeConfiguration<DevelopmentRefundControlRecord>
{

    public void Configure(EntityTypeBuilder<DevelopmentRefundControlRecord> builder)
    {
        builder.ToTable("development_refund_controls", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Receipt);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DevelopmentRefundControlRecord> builder)
    {
        builder
            .Property(record => record.Receipt)
            .HasColumnName("receipt")
            .HasColumnType("text")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Outcome)
            .HasColumnName("outcome")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.AvailableAt)
            .HasColumnName("available_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
