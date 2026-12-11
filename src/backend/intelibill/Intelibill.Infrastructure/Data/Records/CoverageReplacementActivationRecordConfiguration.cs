using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class CoverageReplacementActivationRecordConfiguration
    : IEntityTypeConfiguration<CoverageReplacementActivationRecord>
{

    public void Configure(EntityTypeBuilder<CoverageReplacementActivationRecord> builder)
    {
        builder.ToTable("coverage_replacement_activations", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReplacementId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageReplacementActivationRecord> builder)
    {
        builder
            .Property(record => record.ReplacementId)
            .HasColumnName("replacement_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActivatedAt)
            .HasColumnName("activated_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
