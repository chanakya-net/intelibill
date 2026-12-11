using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class ReductionManifestPageRecordConfiguration
    : IEntityTypeConfiguration<ReductionManifestPageRecord>
{

    public void Configure(EntityTypeBuilder<ReductionManifestPageRecord> builder)
    {
        builder.ToTable("reduction_manifest_pages", table => table.ExcludeFromMigrations());
        builder.HasKey(
                record => new { record.AccountId, record.ScheduleId, record.Generation, record.PageIndex });
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ReductionManifestPageRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ReductionManifestPageRecord> builder)
    {
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.Digest)
            .HasColumnName("digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Payload)
            .HasColumnName("payload")
            .HasColumnType("bytea")
            .IsRequired(true);
        builder
            .Property(record => record.Assertion)
            .HasColumnName("assertion")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.PublicKey)
            .HasColumnName("public_key")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ReductionManifestPageRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ScheduleId)
            .HasColumnName("schedule_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.PageIndex)
            .HasColumnName("page_index")
            .HasColumnType("integer")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.PageCount)
            .HasColumnName("page_count")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ReductionManifestPageRecord> builder)
    {
        builder
            .Property(record => record.EventId)
            .HasColumnName("event_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TotalSourceShops)
            .HasColumnName("total_source_shops")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.RetainedShopCount)
            .HasColumnName("retained_shop_count")
            .HasColumnType("integer")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<ReductionManifestPageRecord> builder)
    {
        builder
            .Property(record => record.SourceBindingDigest)
            .HasColumnName("source_binding_digest")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.RetainedBindingDigest)
            .HasColumnName("retained_binding_digest")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
