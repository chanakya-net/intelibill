using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalClosureReopeningRecordConfiguration
    : IEntityTypeConfiguration<OperationalClosureReopeningRecord>
{

    public void Configure(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        builder.ToTable("operational_closure_reopenings", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        builder
            .Property(record => record.MfaVerifiedAt)
            .HasColumnName("mfa_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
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
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ClosureId)
            .HasColumnName("closure_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        builder
            .Property(record => record.Version)
            .HasColumnName("version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.PriorRevision)
            .HasColumnName("prior_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.OpensShop)
            .HasColumnName("opens_shop")
            .HasColumnType("boolean")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Basis)
            .HasColumnName("basis")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        builder
            .Property(record => record.StartsAt)
            .HasColumnName("starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PaidThrough)
            .HasColumnName("paid_through")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        builder
            .Property(record => record.AccessEndsAt)
            .HasColumnName("access_ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ImpactDigest)
            .HasColumnName("impact_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.OwnerConsentAction)
            .HasColumnName("owner_consent_action")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.OwnerConsentUserId)
            .HasColumnName("owner_consent_user_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OwnerConsentAt)
            .HasColumnName("owner_consent_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        builder
            .Property(record => record.OwnerConsentReference)
            .HasColumnName("owner_consent_reference")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.OwnerConsentEvidence)
            .HasColumnName("owner_consent_evidence")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.EvaluatedAt)
            .HasColumnName("evaluated_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ReopenedAt)
            .HasColumnName("reopened_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<OperationalClosureReopeningRecord> builder)
    {
        builder
            .Property(record => record.ReopenedBy)
            .HasColumnName("reopened_by")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SessionId)
            .HasColumnName("session_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
