using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferProposalRecordConfiguration
    : IEntityTypeConfiguration<CoverageTransferProposalRecord>
{

    public void Configure(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        builder.ToTable("coverage_transfer_proposals", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.TransferId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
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
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RetiredReason)
            .HasColumnName("retired_reason")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.RetiredAt)
            .HasColumnName("retired_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.FundingDigest)
            .HasColumnName("funding_digest")
            .HasColumnType("text")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        builder
            .Property(record => record.TransferId)
            .HasColumnName("transfer_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ProposalRevision)
            .HasColumnName("proposal_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.SourceAccountId)
            .HasColumnName("source_account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SourceAccountName)
            .HasColumnName("source_account_name")
            .HasColumnType("character varying(120)")
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.DestinationAccountId)
            .HasColumnName("destination_account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        builder
            .Property(record => record.SourceTermId)
            .HasColumnName("source_term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.SourceAffiliationId)
            .HasColumnName("source_affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Treatment)
            .HasColumnName("treatment")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        builder
            .Property(record => record.CutoverAt)
            .HasColumnName("cutover_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.SourcePaidThroughAt)
            .HasColumnName("source_paid_through_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        builder
            .Property(record => record.ObservedPermitCount)
            .HasColumnName("observed_permit_count")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.ObservedPermitDeadline)
            .HasColumnName("observed_permit_deadline")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.LastContactAt)
            .HasColumnName("last_contact_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.ObservedAt)
            .HasColumnName("observed_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PermitDigest)
            .HasColumnName("permit_digest")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        builder
            .Property(record => record.EvidenceDigest)
            .HasColumnName("evidence_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.TermsDigest)
            .HasColumnName("terms_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RequestReason)
            .HasColumnName("request_reason")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500)
            .IsRequired(true);
        builder
            .Property(record => record.RequesterId)
            .HasColumnName("requester_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequesterMemberId)
            .HasColumnName("requester_member_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<CoverageTransferProposalRecord> builder)
    {
        builder
            .Property(record => record.RequesterRevision)
            .HasColumnName("requester_revision")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
