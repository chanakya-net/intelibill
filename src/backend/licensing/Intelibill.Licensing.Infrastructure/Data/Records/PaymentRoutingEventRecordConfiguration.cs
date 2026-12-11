using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentRoutingEventRecordConfiguration
    : IEntityTypeConfiguration<PaymentRoutingEventRecord>
{

    public void Configure(EntityTypeBuilder<PaymentRoutingEventRecord> builder)
    {
        builder.ToTable("payment_routing_events", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Sequence);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentRoutingEventRecord> builder)
    {
        builder
            .Property(record => record.Sequence)
            .HasColumnName("sequence")
            .HasColumnType("bigint").UseIdentityAlwaysColumn()
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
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
