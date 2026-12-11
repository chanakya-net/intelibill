using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ReductionObserveShopsResultConfiguration
    : IEntityTypeConfiguration<ReductionObserveShopsResult>
{

    public void Configure(EntityTypeBuilder<ReductionObserveShopsResult> builder)
    {
        builder.HasNoKey().ToFunction("reduction_observe_shops");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ReductionObserveShopsResult> builder)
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
            .Property(row => row.ActiveMembers)
            .HasColumnName("active_members")
            .HasColumnType("integer");
        builder
            .Property(row => row.SeatHash)
            .HasColumnName("seat_hash")
            .HasColumnType("text");
        builder
            .Property(row => row.HasPendingAffiliation)
            .HasColumnName("has_pending_affiliation")
            .HasColumnType("boolean");
    }
}
