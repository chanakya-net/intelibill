using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class CoverageTransferApprovalRecordConfiguration
    : IEntityTypeConfiguration<CoverageTransferApprovalRecord>
{

    public void Configure(EntityTypeBuilder<CoverageTransferApprovalRecord> builder)
    {
        builder.ToTable("coverage_transfer_approvals", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.TransferId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageTransferApprovalRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<CoverageTransferApprovalRecord> builder)
    {
        builder
            .Property(record => record.ReviewDigest)
            .HasColumnName("review_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Consents)
            .HasColumnName("consents")
            .HasColumnType("uuid[]")
            .IsRequired(true);
        builder
            .Property(record => record.CutoverAt)
            .HasColumnName("cutover_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PaidThroughAt)
            .HasColumnName("paid_through_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PrepareEvent)
            .HasColumnName("prepare_event")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.DecidedAt)
            .HasColumnName("decided_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<CoverageTransferApprovalRecord> builder)
    {
        builder
            .Property(record => record.TransferId)
            .HasColumnName("transfer_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.SourceAccountId)
            .HasColumnName("source_account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.DestinationAccountId)
            .HasColumnName("destination_account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationId)
            .HasColumnName("affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<CoverageTransferApprovalRecord> builder)
    {
        builder
            .Property(record => record.SourceTermId)
            .HasColumnName("source_term_id")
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
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<CoverageTransferApprovalRecord> builder)
    {
        builder
            .Property(record => record.Hash)
            .HasColumnName("hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
