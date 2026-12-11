using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class OperationalRestrictionReleaseRecordConfiguration
    : IEntityTypeConfiguration<OperationalRestrictionReleaseRecord>
{

    public void Configure(EntityTypeBuilder<OperationalRestrictionReleaseRecord> builder)
    {
        builder.ToTable("operational_restriction_releases", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<OperationalRestrictionReleaseRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<OperationalRestrictionReleaseRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.RestrictionId)
            .HasColumnName("restriction_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Version)
            .HasColumnName("version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.PriorRevision)
            .HasColumnName("prior_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<OperationalRestrictionReleaseRecord> builder)
    {
        builder
            .Property(record => record.ReleasedAt)
            .HasColumnName("released_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ReleasedBy)
            .HasColumnName("released_by")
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
            .Property(record => record.Reason)
            .HasColumnName("reason")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<OperationalRestrictionReleaseRecord> builder)
    {
        builder
            .Property(record => record.OperationKey)
            .HasColumnName("operation_key")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PayloadDigest)
            .HasColumnName("payload_digest")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
