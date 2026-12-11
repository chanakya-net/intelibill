using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class TrialExtensionReceiptRecordConfiguration
    : IEntityTypeConfiguration<TrialExtensionReceiptRecord>
{

    public void Configure(EntityTypeBuilder<TrialExtensionReceiptRecord> builder)
    {
        builder.ToTable("trial_extension_receipts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ExtensionId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<TrialExtensionReceiptRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<TrialExtensionReceiptRecord> builder)
    {
        builder
            .Property(record => record.AccountTrialCapReached)
            .HasColumnName("account_trial_cap_reached")
            .HasColumnType("boolean")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<TrialExtensionReceiptRecord> builder)
    {
        builder
            .Property(record => record.ExtensionId)
            .HasColumnName("extension_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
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
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<TrialExtensionReceiptRecord> builder)
    {
        builder
            .Property(record => record.SessionId)
            .HasColumnName("session_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("character varying(500)")
            .HasMaxLength(500)
            .IsRequired(true);
        builder
            .Property(record => record.ReviewReference)
            .HasColumnName("review_reference")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(true);
        builder
            .Property(record => record.PayloadDigest)
            .HasColumnName("payload_digest")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<TrialExtensionReceiptRecord> builder)
    {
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
    }
}
