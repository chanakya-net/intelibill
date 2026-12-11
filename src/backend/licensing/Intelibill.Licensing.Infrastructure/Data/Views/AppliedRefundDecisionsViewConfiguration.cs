using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Views;

internal sealed class AppliedRefundDecisionsViewConfiguration : IEntityTypeConfiguration<AppliedRefundDecisionsView>
{

    public void Configure(EntityTypeBuilder<AppliedRefundDecisionsView> builder)
    {
        ConfigureFields1(builder);
        ConfigureFields2(builder);
        ConfigureFields3(builder);
        ConfigureFields4(builder);
    }

    private static void ConfigureFields1(EntityTypeBuilder<AppliedRefundDecisionsView> builder)
    {
        builder.HasNoKey().ToView("applied_refund_decisions", "public");
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.DecisionId)
            .HasColumnName("decision_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ApprovalId)
            .HasColumnName("approval_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.RefundRequestId)
            .HasColumnName("refund_request_id")
            .HasColumnType("uuid");
    }

    private static void ConfigureFields2(EntityTypeBuilder<AppliedRefundDecisionsView> builder)
    {
        builder
            .Property(row => row.Treatment)
            .HasColumnName("treatment")
            .HasColumnType("text");
        builder
            .Property(row => row.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.TermRevision)
            .HasColumnName("term_revision")
            .HasColumnType("bigint");
        builder
            .Property(row => row.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.PreviousPaidThrough)
            .HasColumnName("previous_paid_through")
            .HasColumnType("timestamp with time zone");
    }

    private static void ConfigureFields3(EntityTypeBuilder<AppliedRefundDecisionsView> builder)
    {
        builder
            .Property(row => row.PreviousAccessEndsAt)
            .HasColumnName("previous_access_ends_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.NewPaidThrough)
            .HasColumnName("new_paid_through")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.NewAccessEndsAt)
            .HasColumnName("new_access_ends_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.ShopCount)
            .HasColumnName("shop_count")
            .HasColumnType("integer");
        builder
            .Property(row => row.Shops)
            .HasColumnName("shops")
            .HasColumnType("jsonb");
    }

    private static void ConfigureFields4(EntityTypeBuilder<AppliedRefundDecisionsView> builder)
    {
        builder
            .Property(row => row.DecidedAt)
            .HasColumnName("decided_at")
            .HasColumnType("timestamp with time zone");
    }
}
