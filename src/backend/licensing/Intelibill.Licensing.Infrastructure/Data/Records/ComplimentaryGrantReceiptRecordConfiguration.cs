using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ComplimentaryGrantReceiptRecordConfiguration
    : IEntityTypeConfiguration<ComplimentaryGrantReceiptRecord>
{

    public void Configure(EntityTypeBuilder<ComplimentaryGrantReceiptRecord> builder)
    {
        builder.ToTable("complimentary_grant_receipts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.GrantId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ComplimentaryGrantReceiptRecord> builder)
    {
        builder
            .Property(record => record.GrantId)
            .HasColumnName("grant_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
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
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500)
            .IsRequired(true);
        builder
            .Property(record => record.PayloadDigest)
            .HasColumnName("payload_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.SourceHash)
            .HasColumnName("source_hash")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ExpectedVersion)
            .HasColumnName("expected_version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PaymentOrderId)
            .HasColumnName("payment_order_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }
}
