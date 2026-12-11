using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingInvitationIssueReceiptRecordConfiguration
    : IEntityTypeConfiguration<BillingInvitationIssueReceiptRecord>
{

    public void Configure(EntityTypeBuilder<BillingInvitationIssueReceiptRecord> builder)
    {
        builder.ToTable("billing_invitation_issue_receipts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.ActorId, record.OperationKey });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingInvitationIssueReceiptRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("bytea")
            .IsRequired(true);
    }
}
