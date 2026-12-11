using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingOwnershipProposalRecordConfiguration
    : IEntityTypeConfiguration<BillingOwnershipProposalRecord>
{

    public void Configure(EntityTypeBuilder<BillingOwnershipProposalRecord> builder)
    {
        builder.ToTable("billing_ownership_proposals", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingOwnershipProposalRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<BillingOwnershipProposalRecord> builder)
    {
        builder
            .Property(record => record.ResponsibilityPolicyVersion)
            .HasColumnName("responsibility_policy_version")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<BillingOwnershipProposalRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountName)
            .HasColumnName("account_name")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.OwnerActorId)
            .HasColumnName("owner_actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OwnerMemberId)
            .HasColumnName("owner_member_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<BillingOwnershipProposalRecord> builder)
    {
        builder
            .Property(record => record.OwnerRevision)
            .HasColumnName("owner_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.RecipientActorId)
            .HasColumnName("recipient_actor_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.RecipientMemberships)
            .HasColumnName("recipient_memberships")
            .HasColumnType("jsonb")
            .IsRequired(false);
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
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<BillingOwnershipProposalRecord> builder)
    {
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
