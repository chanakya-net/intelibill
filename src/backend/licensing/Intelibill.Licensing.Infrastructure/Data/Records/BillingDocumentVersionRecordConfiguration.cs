using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingDocumentVersionRecordConfiguration
    : IEntityTypeConfiguration<BillingDocumentVersionRecord>
{

    public void Configure(EntityTypeBuilder<BillingDocumentVersionRecord> builder)
    {
        builder.ToTable("billing_document_versions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.VersionId });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingDocumentVersionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<BillingDocumentVersionRecord> builder)
    {
        builder
            .Property(record => record.IssuerName)
            .HasColumnName("issuer_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.IssuerReference)
            .HasColumnName("issuer_reference")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.IssuedOn)
            .HasColumnName("issued_on")
            .HasColumnType("date")
            .IsRequired(true);
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PayloadHash)
            .HasColumnName("payload_hash")
            .HasColumnType("text")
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
            .Property(record => record.UploadedAt)
            .HasColumnName("uploaded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.SupersessionReason)
            .HasColumnName("supersession_reason")
            .HasColumnType("text")
            .IsRequired(false);
        builder
            .Property(record => record.SupersedesVersionNumber)
            .HasColumnName("supersedes_version_number")
            .HasColumnType("integer")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<BillingDocumentVersionRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.DocumentId)
            .HasColumnName("document_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.VersionId)
            .HasColumnName("version_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.VersionNumber)
            .HasColumnName("version_number")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.SupersedesVersionId)
            .HasColumnName("supersedes_version_id")
            .HasColumnType("uuid")
            .IsRequired(false);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<BillingDocumentVersionRecord> builder)
    {
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.MediaType)
            .HasColumnName("media_type")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.FileName)
            .HasColumnName("file_name")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ByteLength)
            .HasColumnName("byte_length")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<BillingDocumentVersionRecord> builder)
    {
        builder
            .Property(record => record.ContentSha256)
            .HasColumnName("content_sha256")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Content)
            .HasColumnName("content")
            .HasColumnType("bytea")
            .IsRequired(true);
    }
}
