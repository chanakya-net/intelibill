using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentAttemptRecordConfiguration
    : IEntityTypeConfiguration<PaymentAttemptRecord>
{

    public void Configure(EntityTypeBuilder<PaymentAttemptRecord> builder)
    {
        builder.ToTable("payment_attempts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AttemptId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentAttemptRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<PaymentAttemptRecord> builder)
    {
        builder
            .Property(record => record.Currency)
            .HasColumnName("currency")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.SnapshotHash)
            .HasColumnName("snapshot_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.SelectionRevision)
            .HasColumnName("selection_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<PaymentAttemptRecord> builder)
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
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<PaymentAttemptRecord> builder)
    {
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("character varying(40)")
            .HasMaxLength(40)
            .IsRequired(true);
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("character varying(20)")
            .HasMaxLength(20)
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<PaymentAttemptRecord> builder)
    {
        builder
            .Property(record => record.ConfigurationVersion)
            .HasColumnName("configuration_version")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.AmountPaise)
            .HasColumnName("amount_paise")
            .HasColumnType("bigint")
            .IsRequired(true);
    }
}
