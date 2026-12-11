using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentFulfilmentRecordConfiguration
    : IEntityTypeConfiguration<PaymentFulfilmentRecord>
{

    public void Configure(EntityTypeBuilder<PaymentFulfilmentRecord> builder)
    {
        builder.ToTable("payment_fulfilments", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentFulfilmentRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<PaymentFulfilmentRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AttemptId)
            .HasColumnName("attempt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PolicyVersion)
            .HasColumnName("policy_version")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<PaymentFulfilmentRecord> builder)
    {
        builder
            .Property(record => record.FulfilledAt)
            .HasColumnName("fulfilled_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ManualReceiptId)
            .HasColumnName("manual_receipt_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.PredecessorTermId)
            .HasColumnName("predecessor_term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.PaymentEffectiveAt)
            .HasColumnName("payment_effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
        builder
            .Property(record => record.GraceDaysIncluded)
            .HasColumnName("grace_days_included")
            .HasColumnType("integer")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<PaymentFulfilmentRecord> builder)
    {
        builder
            .Property(record => record.RenewalPolicyVersion)
            .HasColumnName("renewal_policy_version")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.PlanSwitchAt)
            .HasColumnName("plan_switch_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
