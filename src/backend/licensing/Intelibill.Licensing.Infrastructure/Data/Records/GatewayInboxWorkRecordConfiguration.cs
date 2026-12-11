using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class GatewayInboxWorkRecordConfiguration
    : IEntityTypeConfiguration<GatewayInboxWorkRecord>
{

    public void Configure(EntityTypeBuilder<GatewayInboxWorkRecord> builder)
    {
        builder.ToTable("gateway_inbox_work", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.InboxId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<GatewayInboxWorkRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<GatewayInboxWorkRecord> builder)
    {
        builder
            .Property(record => record.InboxId)
            .HasColumnName("inbox_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Status)
            .HasColumnName("status")
            .HasColumnType("text")
            .HasDefaultValueSql("'Pending'::text")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Outcome)
            .HasColumnName("outcome")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.LastFailure)
            .HasColumnName("last_failure")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.Attempts)
            .HasColumnName("attempts")
            .HasColumnType("integer")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<GatewayInboxWorkRecord> builder)
    {
        builder
            .Property(record => record.NextAttemptAt)
            .HasColumnName("next_attempt_at")
            .HasColumnType("timestamp with time zone")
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
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<GatewayInboxWorkRecord> builder)
    {
        builder
            .Property(record => record.FinishedAt)
            .HasColumnName("finished_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
