using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingOwnershipAcceptanceRecordConfiguration
    : IEntityTypeConfiguration<BillingOwnershipAcceptanceRecord>
{

    public void Configure(EntityTypeBuilder<BillingOwnershipAcceptanceRecord> builder)
    {
        builder.ToTable("billing_ownership_acceptances", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.TransferId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingOwnershipAcceptanceRecord> builder)
    {
        builder
            .Property(record => record.TransferId)
            .HasColumnName("transfer_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RecipientActorId)
            .HasColumnName("recipient_actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RecipientMemberId)
            .HasColumnName("recipient_member_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RecipientBeforeRevision)
            .HasColumnName("recipient_before_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.RecipientAfterRevision)
            .HasColumnName("recipient_after_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.OwnerAfterRevision)
            .HasColumnName("owner_after_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
