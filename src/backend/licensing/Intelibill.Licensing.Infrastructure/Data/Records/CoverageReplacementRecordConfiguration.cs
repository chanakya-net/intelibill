using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageReplacementRecordConfiguration
    : IEntityTypeConfiguration<CoverageReplacementRecord>
{

    public void Configure(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
        builder.ToTable("coverage_replacements", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReplacementId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
        ConfigureColumns3(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
        ConfigureColumns2Fields1(builder);
        ConfigureColumns2Fields2(builder);
        ConfigureColumns2Fields3(builder);
    }

    private static void ConfigureColumns3(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
        builder
            .Property(record => record.SuccessorTermId)
            .HasColumnName("successor_term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.IncomingCoverageFrom)
            .HasColumnName("incoming_coverage_from")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
        builder
            .Property(record => record.ReplacementId)
            .HasColumnName("replacement_id")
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
            .Property(record => record.OutgoingShopId)
            .HasColumnName("outgoing_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OutgoingShopName)
            .HasColumnName("outgoing_shop_name")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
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

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
        builder
            .Property(record => record.MemberAllowance)
            .HasColumnName("member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns2Fields1(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
        builder
            .Property(record => record.PermitDeadline)
            .HasColumnName("permit_deadline")
            .HasColumnType("timestamp with time zone")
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
    }

    private static void ConfigureColumns2Fields2(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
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
        builder
            .Property(record => record.SourceHash)
            .HasColumnName("source_hash")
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
    }

    private static void ConfigureColumns2Fields3(EntityTypeBuilder<CoverageReplacementRecord> builder)
    {
        builder
            .Property(record => record.ConsentEvent)
            .HasColumnName("consent_event")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.RevokeEvent)
            .HasColumnName("revoke_event")
            .HasColumnType("uuid")
            .IsRequired(false);
    }
}
