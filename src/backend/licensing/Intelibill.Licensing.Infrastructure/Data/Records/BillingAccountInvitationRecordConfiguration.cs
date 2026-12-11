using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingAccountInvitationRecordConfiguration
    : IEntityTypeConfiguration<BillingAccountInvitationRecord>
{

    public void Configure(EntityTypeBuilder<BillingAccountInvitationRecord> builder)
    {
        builder.ToTable("billing_account_invitations", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingAccountInvitationRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<BillingAccountInvitationRecord> builder)
    {
        builder
            .Property(record => record.AcceptedMemberId)
            .HasColumnName("accepted_member_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<BillingAccountInvitationRecord> builder)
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
            .Property(record => record.InvitedActorId)
            .HasColumnName("invited_actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.IssuerActorId)
            .HasColumnName("issuer_actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.IssuerRevision)
            .HasColumnName("issuer_revision")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<BillingAccountInvitationRecord> builder)
    {
        builder
            .Property(record => record.AccountName)
            .HasColumnName("account_name")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.ProofHash)
            .HasColumnName("proof_hash")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.SealedProof)
            .HasColumnName("sealed_proof")
            .HasColumnType("text")
            .IsRequired(false);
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

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<BillingAccountInvitationRecord> builder)
    {
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("integer")
            .HasDefaultValueSql("1")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AcceptedAt)
            .HasColumnName("accepted_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
