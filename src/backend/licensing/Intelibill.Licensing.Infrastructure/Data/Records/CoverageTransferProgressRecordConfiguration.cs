using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferProgressRecordConfiguration
    : IEntityTypeConfiguration<CoverageTransferProgressRecord>
{

    public void Configure(EntityTypeBuilder<CoverageTransferProgressRecord> builder)
    {
        builder.ToTable("coverage_transfer_progress", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.TransferId, record.Sequence });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageTransferProgressRecord> builder)
    {
        builder
            .Property(record => record.TransferId)
            .HasColumnName("transfer_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.SourceAccountId)
            .HasColumnName("source_account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Sequence)
            .HasColumnName("sequence")
            .HasColumnType("integer")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
