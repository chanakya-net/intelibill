using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class ShopEffectivePaidLinkResultConfiguration
    : IEntityTypeConfiguration<ShopEffectivePaidLinkResult>
{

    public void Configure(EntityTypeBuilder<ShopEffectivePaidLinkResult> builder)
    {
        builder.HasNoKey().ToFunction("shop_effective_paid_link");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ShopEffectivePaidLinkResult> builder)
    {
        builder
            .Property(row => row.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.CoverageFrom)
            .HasColumnName("coverage_from")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.CoverageEndsAt)
            .HasColumnName("coverage_ends_at")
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
            .Property(row => row.IsReleased)
            .HasColumnName("is_released")
            .HasColumnType("boolean");
    }
}
