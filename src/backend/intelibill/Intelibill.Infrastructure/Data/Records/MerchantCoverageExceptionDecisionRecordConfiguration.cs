using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class MerchantCoverageExceptionDecisionRecordConfiguration
    : IEntityTypeConfiguration<MerchantCoverageExceptionDecisionRecord>
{

    public void Configure(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        builder.ToTable(
                "merchant_coverage_exception_decisions",
                table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.EventId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        builder
            .Property(record => record.Command)
            .HasColumnName("command")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.Assertion)
            .HasColumnName("assertion")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PublicKey)
            .HasColumnName("public_key")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ExceptionId)
            .HasColumnName("exception_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ApprovalId)
            .HasColumnName("approval_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.Phase)
            .HasColumnName("phase")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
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
            .Property(record => record.OutgoingShopId)
            .HasColumnName("outgoing_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OutgoingAffiliationId)
            .HasColumnName("outgoing_affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.IncomingShopId)
            .HasColumnName("incoming_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        builder
            .Property(record => record.IncomingAffiliationId)
            .HasColumnName("incoming_affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RequestedEarlyStartAt)
            .HasColumnName("requested_early_start_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        builder
            .Property(record => record.PaidCutoverAt)
            .HasColumnName("paid_cutover_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.NormalRenewalAt)
            .HasColumnName("normal_renewal_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.OverlapDisposition)
            .HasColumnName("overlap_disposition")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.MemberAllowance)
            .HasColumnName("member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        builder
            .Property(record => record.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PermitCount)
            .HasColumnName("permit_count")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.MaxPermitValidUntil)
            .HasColumnName("max_permit_valid_until")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.PermitDigest)
            .HasColumnName("permit_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.FenceHash)
            .HasColumnName("fence_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<MerchantCoverageExceptionDecisionRecord> builder)
    {
        builder
            .Property(record => record.Outcome)
            .HasColumnName("outcome")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(false);
    }
}
