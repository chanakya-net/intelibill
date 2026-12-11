using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundAccessDecisionRecordConfiguration
    : IEntityTypeConfiguration<RefundAccessDecisionRecord>
{

    public void Configure(EntityTypeBuilder<RefundAccessDecisionRecord> builder)
    {
        builder.ToTable("refund_access_decisions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.DecisionId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundAccessDecisionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<RefundAccessDecisionRecord> builder)
    {
        builder
            .Property(record => record.ShopCount)
            .HasColumnName("shop_count")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.Shops)
            .HasColumnName("shops")
            .HasColumnType("jsonb")
            .IsRequired(true);
        builder
            .Property(record => record.DecidedAt)
            .HasColumnName("decided_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<RefundAccessDecisionRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.DecisionId)
            .HasColumnName("decision_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ApprovalId)
            .HasColumnName("approval_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.RefundRequestId)
            .HasColumnName("refund_request_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Treatment)
            .HasColumnName("treatment")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<RefundAccessDecisionRecord> builder)
    {
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.TermRevision)
            .HasColumnName("term_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.PreviousPaidThrough)
            .HasColumnName("previous_paid_through")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.PreviousAccessEndsAt)
            .HasColumnName("previous_access_ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<RefundAccessDecisionRecord> builder)
    {
        builder
            .Property(record => record.NewPaidThrough)
            .HasColumnName("new_paid_through")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.NewAccessEndsAt)
            .HasColumnName("new_access_ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
