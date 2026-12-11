using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class MerchantCoverageExceptionActivationRecordConfiguration
    : IEntityTypeConfiguration<MerchantCoverageExceptionActivationRecord>
{

    public void Configure(EntityTypeBuilder<MerchantCoverageExceptionActivationRecord> builder)
    {
        builder.ToTable(
                "merchant_coverage_exception_activations",
                table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.ExceptionId, record.Leg });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<MerchantCoverageExceptionActivationRecord> builder)
    {
        builder
            .Property(record => record.ExceptionId)
            .HasColumnName("exception_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Leg)
            .HasColumnName("leg")
            .HasColumnType("text")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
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
            .Property(record => record.ShopRevision)
            .HasColumnName("shop_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ActivatedAt)
            .HasColumnName("activated_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
