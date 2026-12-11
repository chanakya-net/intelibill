using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class CoverageReplacementConsentEventRecordConfiguration
    : IEntityTypeConfiguration<CoverageReplacementConsentEventRecord>
{

    public void Configure(EntityTypeBuilder<CoverageReplacementConsentEventRecord> builder)
    {
        builder.ToTable("coverage_replacement_consent_events", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageReplacementConsentEventRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CoverageReplacementConsentEventRecord> builder)
    {
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.OutgoingShopId)
            .HasColumnName("outgoing_shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.MemberAllowance)
            .HasColumnName("member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.ActiveMembers)
            .HasColumnName("active_members")
            .HasColumnType("integer")
            .IsRequired(false);
        builder
            .Property(record => record.SeatHash)
            .HasColumnName("seat_hash")
            .HasColumnType("text")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CoverageReplacementConsentEventRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ReplacementId)
            .HasColumnName("replacement_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CoverageReplacementConsentEventRecord> builder)
    {
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.MembershipId)
            .HasColumnName("membership_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AuthorityVersion)
            .HasColumnName("authority_version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CoverageReplacementConsentEventRecord> builder)
    {
        builder
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
