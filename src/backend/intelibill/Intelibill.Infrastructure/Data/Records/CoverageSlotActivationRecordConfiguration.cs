using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class CoverageSlotActivationRecordConfiguration
    : IEntityTypeConfiguration<CoverageSlotActivationRecord>
{

    public void Configure(EntityTypeBuilder<CoverageSlotActivationRecord> builder)
    {
        builder.ToTable("coverage_slot_activations", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AssignmentId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageSlotActivationRecord> builder)
    {
        builder
            .Property(record => record.AssignmentId)
            .HasColumnName("assignment_id")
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
