using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ReductionReservationReceiptRecordConfiguration
    : IEntityTypeConfiguration<ReductionReservationReceiptRecord>
{

    public void Configure(EntityTypeBuilder<ReductionReservationReceiptRecord> builder)
    {
        builder.ToTable("reduction_reservation_receipts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ReductionReservationReceiptRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ReductionReservationReceiptRecord> builder)
    {
        builder
            .Property(record => record.Command)
            .HasColumnName("command")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.Assertion)
            .HasColumnName("assertion")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PublicKey)
            .HasColumnName("public_key")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ReductionReservationReceiptRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ScheduleId)
            .HasColumnName("schedule_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ReductionReservationReceiptRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Phase)
            .HasColumnName("phase")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.FenceHash)
            .HasColumnName("fence_hash")
            .HasColumnType("text")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<ReductionReservationReceiptRecord> builder)
    {
        builder
            .Property(record => record.Outcome)
            .HasColumnName("outcome")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(false);
    }
}
