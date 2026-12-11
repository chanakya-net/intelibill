using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ReductionFenceShopsResultConfiguration
    : IEntityTypeConfiguration<ReductionFenceShopsResult>
{

    public void Configure(EntityTypeBuilder<ReductionFenceShopsResult> builder)
    {
        builder.HasNoKey().ToFunction("reduction_fence_shops");
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ReductionFenceShopsResult> builder)
    {
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AffiliationId)
            .HasColumnName("affiliation_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.State)
            .HasColumnName("state")
            .HasColumnType("text");
        builder
            .Property(row => row.StartsAt)
            .HasColumnName("starts_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.AccessEndsAt)
            .HasColumnName("access_ends_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.Capacity)
            .HasColumnName("capacity")
            .HasColumnType("integer");
        builder
            .Property(row => row.Members)
            .HasColumnName("members")
            .HasColumnType("integer");
        builder
            .Property(row => row.ActiveMembers)
            .HasColumnName("active_members")
            .HasColumnType("integer");
        builder
            .Property(row => row.SeatHash)
            .HasColumnName("seat_hash")
            .HasColumnType("text");
        builder
            .Property(row => row.SuspensionMode)
            .HasColumnName("suspension_mode")
            .HasColumnType("text");
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ReductionFenceShopsResult> builder)
    {
        builder
            .Property(row => row.Closed)
            .HasColumnName("closed")
            .HasColumnType("boolean");
        builder
            .Property(row => row.AccountRestriction)
            .HasColumnName("account_restriction")
            .HasColumnType("text");
    }
}
