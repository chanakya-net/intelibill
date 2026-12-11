using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CapacityIncreaseRecordConfiguration
    : IEntityTypeConfiguration<CapacityIncreaseRecord>
{

    public void Configure(EntityTypeBuilder<CapacityIncreaseRecord> builder)
    {
        builder.ToTable("capacity_increases", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CapacityIncreaseRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CapacityIncreaseRecord> builder)
    {
        builder
            .Property(record => record.Gross)
            .HasColumnName("gross")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.PlanVersion)
            .HasColumnName("plan_version")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CapacityIncreaseRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ReceiptId)
            .HasColumnName("receipt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CapacityIncreaseRecord> builder)
    {
        builder
            .Property(record => record.ReserveEvent)
            .HasColumnName("reserve_event")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ConsumeEvent)
            .HasColumnName("consume_event")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.TargetRevision)
            .HasColumnName("target_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CapacityIncreaseRecord> builder)
    {
        builder
            .Property(record => record.Capacity)
            .HasColumnName("capacity")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.Members)
            .HasColumnName("members")
            .HasColumnType("integer")
            .IsRequired(true);
    }
}
