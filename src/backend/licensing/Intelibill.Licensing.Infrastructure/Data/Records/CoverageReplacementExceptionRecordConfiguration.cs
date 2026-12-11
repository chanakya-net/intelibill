using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageReplacementExceptionRecordConfiguration
    : IEntityTypeConfiguration<CoverageReplacementExceptionRecord>
{

    public void Configure(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder.ToTable("coverage_replacement_exceptions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ExceptionId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
        ConfigureColumns4(builder);
        ConfigureColumns5(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        ConfigureColumns3Fields1(builder);
        ConfigureColumns3Fields2(builder);
        ConfigureColumns3Fields3(builder);
    }

    private static void ConfigureColumns4(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        ConfigureColumns4Fields1(builder);
        ConfigureColumns4Fields2(builder);
        ConfigureColumns4Fields3(builder);
    }

    private static void ConfigureColumns5(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.AppliedAt)
            .HasColumnName("applied_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.ExceptionId)
            .HasColumnName("exception_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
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
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.ProposalRevision)
            .HasColumnName("proposal_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.OutgoingShopId)
            .HasColumnName("outgoing_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OutgoingShopName)
            .HasColumnName("outgoing_shop_name")
            .HasColumnType("text")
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
        builder
            .Property(record => record.IncomingShopName)
            .HasColumnName("incoming_shop_name")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.IncomingAffiliationId)
            .HasColumnName("incoming_affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Capacity)
            .HasColumnName("capacity")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.MemberAllowance)
            .HasColumnName("member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.NormalRenewalAt)
            .HasColumnName("normal_renewal_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.RequestedEarlyStartAt)
            .HasColumnName("requested_early_start_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PaidCutoverAt)
            .HasColumnName("paid_cutover_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.OverlapDisposition)
            .HasColumnName("overlap_disposition")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.ObservedPermitDeadline)
            .HasColumnName("observed_permit_deadline")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.ObservedAt)
            .HasColumnName("observed_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.LastContactAt)
            .HasColumnName("last_contact_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.LastSynchronizedAt)
            .HasColumnName("last_synchronized_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.ObservedPermitCount)
            .HasColumnName("observed_permit_count")
            .HasColumnType("integer")
            .HasDefaultValueSql("0")
            .ValueGeneratedNever()
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.RequestReason)
            .HasColumnName("request_reason")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500)
            .IsRequired(true);
        builder
            .Property(record => record.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns3Fields1(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.RequesterId)
            .HasColumnName("requester_id")
            .HasColumnType("uuid")
            .IsRequired(true);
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
        builder
            .Property(record => record.RequestHash)
            .HasColumnName("request_hash")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns3Fields2(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.SourceHash)
            .HasColumnName("source_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.TermsDigest)
            .HasColumnName("terms_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.State)
            .HasColumnName("state")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.OutgoingConsentEvent)
            .HasColumnName("outgoing_consent_event")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns3Fields3(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.OutgoingRevokeEvent)
            .HasColumnName("outgoing_revoke_event")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.OutgoingActorId)
            .HasColumnName("outgoing_actor_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns4Fields1(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.OutgoingAuthorityVersion)
            .HasColumnName("outgoing_authority_version")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.OutgoingActiveMembers)
            .HasColumnName("outgoing_active_members")
            .HasColumnType("integer")
            .IsRequired(false);
        builder
            .Property(record => record.OutgoingSeatHash)
            .HasColumnName("outgoing_seat_hash")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.OutgoingConsentedAt)
            .HasColumnName("outgoing_consented_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.IncomingConsentEvent)
            .HasColumnName("incoming_consent_event")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns4Fields2(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.IncomingRevokeEvent)
            .HasColumnName("incoming_revoke_event")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.IncomingActorId)
            .HasColumnName("incoming_actor_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.IncomingAuthorityVersion)
            .HasColumnName("incoming_authority_version")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.IncomingActiveMembers)
            .HasColumnName("incoming_active_members")
            .HasColumnType("integer")
            .IsRequired(false);
        builder
            .Property(record => record.IncomingSeatHash)
            .HasColumnName("incoming_seat_hash")
            .HasColumnType("text")
            .IsRequired(false);
    }

    private static void ConfigureColumns4Fields3(EntityTypeBuilder<CoverageReplacementExceptionRecord> builder)
    {
        builder
            .Property(record => record.IncomingConsentedAt)
            .HasColumnName("incoming_consented_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.ApprovedAt)
            .HasColumnName("approved_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
