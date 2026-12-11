using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentAttemptSessionRecordConfiguration
    : IEntityTypeConfiguration<PaymentAttemptSessionRecord>
{

    public void Configure(EntityTypeBuilder<PaymentAttemptSessionRecord> builder)
    {
        builder.ToTable("payment_attempt_sessions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AttemptId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentAttemptSessionRecord> builder)
    {
        builder
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderOrderReference)
            .HasColumnName("provider_order_reference")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.LauncherFlow)
            .HasColumnName("launcher_flow")
            .HasColumnType("character varying(40)")
            .HasMaxLength(40)
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
