using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class SubscriptionTermFactRecordConfiguration
    : IEntityTypeConfiguration<SubscriptionTermFactRecord>
{

    public void Configure(EntityTypeBuilder<SubscriptionTermFactRecord> builder)
    {
        builder.ToTable("subscription_term_facts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.TermId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<SubscriptionTermFactRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<SubscriptionTermFactRecord> builder)
    {
        builder
            .Property(record => record.PlanVersionId)
            .HasColumnName("plan_version_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.SourceReference)
            .HasColumnName("source_reference")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.DevelopmentFixture)
            .HasColumnName("development_fixture")
            .HasColumnType("boolean")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<SubscriptionTermFactRecord> builder)
    {
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Basis)
            .HasColumnName("basis")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.BillingPeriod)
            .HasColumnName("billing_period")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.AnchorLocal)
            .HasColumnName("anchor_local")
            .HasColumnType("timestamp without time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<SubscriptionTermFactRecord> builder)
    {
        builder
            .Property(record => record.TimeZone)
            .HasColumnName("time_zone")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PeriodOrdinal)
            .HasColumnName("period_ordinal")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.CalendarVersion)
            .HasColumnName("calendar_version")
            .HasColumnType("character varying(40)")
            .HasMaxLength(40)
            .IsRequired(true);
        builder
            .Property(record => record.AccessPolicyVersion)
            .HasColumnName("access_policy_version")
            .HasColumnType("character varying(40)")
            .HasMaxLength(40)
            .IsRequired(true);
        builder
            .Property(record => record.MemberAllowance)
            .HasColumnName("member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<SubscriptionTermFactRecord> builder)
    {
        builder
            .Property(record => record.PricePaise)
            .HasColumnName("price_paise")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.Currency)
            .HasColumnName("currency")
            .HasColumnType("text")
            .IsRequired(false);
    }
}
