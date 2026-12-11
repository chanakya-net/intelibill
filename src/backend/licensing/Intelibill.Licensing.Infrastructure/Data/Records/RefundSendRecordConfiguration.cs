using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundSendRecordConfiguration
    : IEntityTypeConfiguration<RefundSendRecord>
{

    public void Configure(EntityTypeBuilder<RefundSendRecord> builder)
    {
        builder.ToTable("refund_sends", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReservationId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundSendRecord> builder)
    {
        builder
            .Property(record => record.ReservationId)
            .HasColumnName("reservation_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.StartedAt)
            .HasColumnName("started_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
