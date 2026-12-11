using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageReplacementExceptionApprovalRecordConfiguration
    : IEntityTypeConfiguration<CoverageReplacementExceptionApprovalRecord>
{

    public void Configure(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        builder.ToTable(
                "coverage_replacement_exception_approvals",
                table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ApprovalId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        builder
            .Property(record => record.MerchantPermitCount)
            .HasColumnName("merchant_permit_count")
            .HasColumnType("integer")
            .IsRequired(false);
        builder
            .Property(record => record.MerchantMaxPermitEnd)
            .HasColumnName("merchant_max_permit_end")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.MerchantPermitDigest)
            .HasColumnName("merchant_permit_digest")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.ConsumeReceiptEvent)
            .HasColumnName("consume_receipt_event")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.CourtesyGrantId)
            .HasColumnName("courtesy_grant_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.CourtesyTermId)
            .HasColumnName("courtesy_term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.AppliedAt)
            .HasColumnName("applied_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        builder
            .Property(record => record.ApprovalId)
            .HasColumnName("approval_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ExceptionId)
            .HasColumnName("exception_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        builder
            .Property(record => record.AdminId)
            .HasColumnName("admin_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SessionId)
            .HasColumnName("session_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.MfaVerifiedAt)
            .HasColumnName("mfa_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.AuthorizedAt)
            .HasColumnName("authorized_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.DecidedAt)
            .HasColumnName("decided_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PayloadDigest)
            .HasColumnName("payload_digest")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        builder
            .Property(record => record.ExpectedProposalRevision)
            .HasColumnName("expected_proposal_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedSourceHash)
            .HasColumnName("expected_source_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedTermsDigest)
            .HasColumnName("expected_terms_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedGrantVersion)
            .HasColumnName("expected_grant_version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.Disposition)
            .HasColumnName("disposition")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500)
            .IsRequired(true);
        builder
            .Property(record => record.PrepareEvent)
            .HasColumnName("prepare_event")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PrepareExpiresAt)
            .HasColumnName("prepare_expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ConsumeEvent)
            .HasColumnName("consume_event")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.AbortEvent)
            .HasColumnName("abort_event")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<CoverageReplacementExceptionApprovalRecord> builder)
    {
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.OutcomeReason)
            .HasColumnName("outcome_reason")
            .HasColumnType("text")
            .IsRequired(false);
    }
}
