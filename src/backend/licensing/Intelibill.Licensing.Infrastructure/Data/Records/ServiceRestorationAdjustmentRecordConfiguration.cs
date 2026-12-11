using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ServiceRestorationAdjustmentRecordConfiguration
    : IEntityTypeConfiguration<ServiceRestorationAdjustmentRecord>
{

    public void Configure(EntityTypeBuilder<ServiceRestorationAdjustmentRecord> builder)
    {
        builder.ToTable("service_restoration_adjustments", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.GrantId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ServiceRestorationAdjustmentRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.GrantId)
            .HasColumnName("grant_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.PaidTermId)
            .HasColumnName("paid_term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
