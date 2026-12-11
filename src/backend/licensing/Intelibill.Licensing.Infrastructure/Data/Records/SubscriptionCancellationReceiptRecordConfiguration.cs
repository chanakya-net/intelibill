using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class SubscriptionCancellationReceiptRecordConfiguration
    : IEntityTypeConfiguration<SubscriptionCancellationReceiptRecord>
{

    public void Configure(EntityTypeBuilder<SubscriptionCancellationReceiptRecord> builder)
    {
        builder.ToTable("subscription_cancellation_receipts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ChangeId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<SubscriptionCancellationReceiptRecord> builder)
    {
        builder
            .Property(record => record.ChangeId)
            .HasColumnName("change_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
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
        builder
            .Property(record => record.MembershipRevision)
            .HasColumnName("membership_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PayloadHash)
            .HasColumnName("payload_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.SourceHash)
            .HasColumnName("source_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
