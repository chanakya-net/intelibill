using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class TrialExtensionRecordConfiguration
    : IEntityTypeConfiguration<TrialExtensionRecord>
{

    public void Configure(EntityTypeBuilder<TrialExtensionRecord> builder)
    {
        builder.ToTable("trial_extensions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ExtensionId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<TrialExtensionRecord> builder)
    {
        builder
            .Property(record => record.ExtensionId)
            .HasColumnName("extension_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.PreviousEndsAt)
            .HasColumnName("previous_ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.EndsAt)
            .HasColumnName("ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.PolicyVersion)
            .HasColumnName("policy_version")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
