using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentReviewDecisionRecordConfiguration
    : IEntityTypeConfiguration<PaymentReviewDecisionRecord>
{

    public void Configure(EntityTypeBuilder<PaymentReviewDecisionRecord> builder)
    {
        builder.ToTable("payment_review_decisions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.CaseId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentReviewDecisionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<PaymentReviewDecisionRecord> builder)
    {
        builder
            .Property(record => record.ReviewedSourceHash)
            .HasColumnName("reviewed_source_hash")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.RecoveryPolicy)
            .HasColumnName("recovery_policy")
            .HasColumnType("text")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<PaymentReviewDecisionRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.CaseId)
            .HasColumnName("case_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AdminId)
            .HasColumnName("admin_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.SessionId)
            .HasColumnName("session_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<PaymentReviewDecisionRecord> builder)
    {
        builder
            .Property(record => record.Action)
            .HasColumnName("action")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Disposition)
            .HasColumnName("disposition")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.MfaVerifiedAt)
            .HasColumnName("mfa_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.DecidedAt)
            .HasColumnName("decided_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ProtectedPayload)
            .HasColumnName("protected_payload")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<PaymentReviewDecisionRecord> builder)
    {
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(false);
        builder
            .Property(record => record.AcceptedSourceHash)
            .HasColumnName("accepted_source_hash")
            .HasColumnType("text")
            .IsRequired(false);
    }
}
