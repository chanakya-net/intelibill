using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PendingPaymentAttemptRecordConfiguration
    : IEntityTypeConfiguration<PendingPaymentAttemptRecord>
{

    public void Configure(EntityTypeBuilder<PendingPaymentAttemptRecord> builder)
    {
        builder.ToTable("pending_payment_attempts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AttemptId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PendingPaymentAttemptRecord> builder)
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
            .Property(record => record.NextAttemptAt)
            .HasColumnName("next_attempt_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        // The runtime can insert this due-work row but cannot SELECT it for generated-value readback.
        // Explicit CLR zero/false are the catalog defaults; do not introduce RETURNING across that grant boundary.
        builder
            .Property(record => record.Attempts)
            .HasColumnName("attempts")
            .HasColumnType("integer")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Completed)
            .HasColumnName("completed")
            .HasColumnType("boolean")
            .HasDefaultValueSql("false")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.LeaseToken)
            .HasColumnName("lease_token")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.LeaseExpiresAt)
            .HasColumnName("lease_expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
