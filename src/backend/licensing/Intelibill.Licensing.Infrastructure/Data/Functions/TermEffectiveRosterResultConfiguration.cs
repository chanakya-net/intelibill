using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class TermEffectiveRosterResultConfiguration
    : IEntityTypeConfiguration<TermEffectiveRosterResult>
{

    public void Configure(EntityTypeBuilder<TermEffectiveRosterResult> builder)
    {
        builder.HasNoKey().ToFunction("term_effective_roster");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<TermEffectiveRosterResult> builder)
    {
        builder
            .Property(row => row.SlotOriginShopId)
            .HasColumnName("slot_origin_shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AffiliationRequestId)
            .HasColumnName("affiliation_request_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.IntervalStartsAt)
            .HasColumnName("interval_starts_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.IntervalEndsAt)
            .HasColumnName("interval_ends_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.SlotAssignmentId)
            .HasColumnName("slot_assignment_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.HandoffId)
            .HasColumnName("handoff_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.HandoffGeneration)
            .HasColumnName("handoff_generation")
            .HasColumnType("bigint");
        builder
            .Property(row => row.IsFinalHolder)
            .HasColumnName("is_final_holder")
            .HasColumnType("boolean");
    }
}
