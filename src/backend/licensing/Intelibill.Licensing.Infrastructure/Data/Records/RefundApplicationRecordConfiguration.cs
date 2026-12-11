using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundApplicationRecordConfiguration
    : IEntityTypeConfiguration<RefundApplicationRecord>
{

    public void Configure(EntityTypeBuilder<RefundApplicationRecord> builder)
    {
        builder.ToTable("refund_applications", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.DecisionId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundApplicationRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.DecisionId)
            .HasColumnName("decision_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Disposition)
            .HasColumnName("disposition")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ObservedAt)
            .HasColumnName("observed_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
