using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Records;

internal sealed class AppliedShopReductionRecordConfiguration
    : IEntityTypeConfiguration<AppliedShopReductionRecord>
{

    public void Configure(EntityTypeBuilder<AppliedShopReductionRecord> builder)
    {
        builder.ToTable("applied_shop_reductions", table => table.ExcludeFromMigrations());
        builder.HasKey(
                record => new { record.ShopId, record.PredecessorTermId, record.SuccessorTermId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<AppliedShopReductionRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<AppliedShopReductionRecord> builder)
    {
        builder
            .Property(record => record.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.PredecessorTermId)
            .HasColumnName("predecessor_term_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.SuccessorTermId)
            .HasColumnName("successor_term_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AffiliationId)
            .HasColumnName("affiliation_id")
            .HasColumnType("uuid")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<AppliedShopReductionRecord> builder)
    {
        builder
            .Property(record => record.ScheduleId)
            .HasColumnName("schedule_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Generation)
            .HasColumnName("generation")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.AppliedEvent)
            .HasColumnName("applied_event")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Members)
            .HasColumnName("members")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.StartsAt)
            .HasColumnName("starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<AppliedShopReductionRecord> builder)
    {
        builder
            .Property(record => record.PaidThrough)
            .HasColumnName("paid_through")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
