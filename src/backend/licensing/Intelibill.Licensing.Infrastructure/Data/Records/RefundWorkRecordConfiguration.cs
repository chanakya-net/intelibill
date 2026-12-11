using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundWorkRecordConfiguration
    : IEntityTypeConfiguration<RefundWorkRecord>
{

    public void Configure(EntityTypeBuilder<RefundWorkRecord> builder)
    {
        builder.ToTable("refund_work", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReservationId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundWorkRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<RefundWorkRecord> builder)
    {
        builder
            .Property(record => record.ReservationId)
            .HasColumnName("reservation_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Token)
            .HasColumnName("token")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.DueAt)
            .HasColumnName("due_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.LeaseUntil)
            .HasColumnName("lease_until")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        // Due-work INSERT permission does not grant SELECT for generated-value readback.
        // CLR initialization matches the existing catalog defaults without RETURNING.
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .HasDefaultValueSql("'Reserved'::text")
            .ValueGeneratedNever()
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<RefundWorkRecord> builder)
    {
        builder
            .Property(record => record.Checks)
            .HasColumnName("checks")
            .HasColumnType("smallint")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.WakePending)
            .HasColumnName("wake_pending")
            .HasColumnType("boolean")
            .HasDefaultValueSql("false")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.RefundReference)
            .HasColumnName("refund_reference")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.CandidateReference)
            .HasColumnName("candidate_reference")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.LastCheck)
            .HasColumnName("last_check")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<RefundWorkRecord> builder)
    {
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(false);
    }
}
