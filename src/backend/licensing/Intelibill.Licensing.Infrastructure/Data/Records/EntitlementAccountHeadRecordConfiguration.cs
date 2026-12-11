using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementAccountHeadRecordConfiguration
    : IEntityTypeConfiguration<EntitlementAccountHeadRecord>
{

    public void Configure(EntityTypeBuilder<EntitlementAccountHeadRecord> builder)
    {
        builder.ToTable("entitlement_account_heads", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AccountId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<EntitlementAccountHeadRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.UpstreamVerifiedAt)
            .HasColumnName("upstream_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.Restriction)
            .HasColumnName("restriction")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ReleasedRevision)
            .HasColumnName("released_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.PreviousReleaseRevision)
            .HasColumnName("previous_release_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
    }
}
