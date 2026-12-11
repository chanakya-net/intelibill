using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class TrialHistoryRecordConfiguration
    : IEntityTypeConfiguration<TrialHistoryRecord>
{

    public void Configure(EntityTypeBuilder<TrialHistoryRecord> builder)
    {
        builder.ToTable("trial_history", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ShopId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<TrialHistoryRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<TrialHistoryRecord> builder)
    {
        builder
            .Property(record => record.AccountTrialCap)
            .HasColumnName("account_trial_cap")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.ActiveMembers)
            .HasColumnName("active_members")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.StartsAt)
            .HasColumnName("starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.EndsAt)
            .HasColumnName("ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.AppliedAt)
            .HasColumnName("applied_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ConsentDigest)
            .HasColumnName("consent_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.DevelopmentFixture)
            .HasColumnName("development_fixture")
            .HasColumnType("boolean")
            .IsRequired(true);
        builder
            .Property(record => record.ComputationVersion)
            .HasColumnName("computation_version")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<TrialHistoryRecord> builder)
    {
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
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
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<TrialHistoryRecord> builder)
    {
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
            .Property(record => record.PolicyId)
            .HasColumnName("policy_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PolicyRevision)
            .HasColumnName("policy_revision")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<TrialHistoryRecord> builder)
    {
        builder
            .Property(record => record.TermsVersion)
            .HasColumnName("terms_version")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.MemberCap)
            .HasColumnName("member_cap")
            .HasColumnType("integer")
            .IsRequired(true);
    }
}
