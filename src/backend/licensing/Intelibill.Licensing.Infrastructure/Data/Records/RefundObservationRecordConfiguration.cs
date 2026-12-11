using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundObservationRecordConfiguration
    : IEntityTypeConfiguration<RefundObservationRecord>
{

    public void Configure(EntityTypeBuilder<RefundObservationRecord> builder)
    {
        builder.ToTable("refund_observations", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ObservationId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundObservationRecord> builder)
    {
        builder
            .Property(record => record.ObservationId)
            .HasColumnName("observation_id")
            .HasColumnType("bigint").UseIdentityAlwaysColumn()
            .IsRequired(true);
        builder
            .Property(record => record.ReservationId)
            .HasColumnName("reservation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ObservedAt)
            .HasColumnName("observed_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.Outcome)
            .HasColumnName("outcome")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RefundReference)
            .HasColumnName("refund_reference")
            .HasColumnType("text")
            .IsRequired(false);
    }
}
