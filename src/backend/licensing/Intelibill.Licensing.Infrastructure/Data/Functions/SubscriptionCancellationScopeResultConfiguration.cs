using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class SubscriptionCancellationScopeResultConfiguration
    : IEntityTypeConfiguration<SubscriptionCancellationScopeResult>
{

    public void Configure(EntityTypeBuilder<SubscriptionCancellationScopeResult> builder)
    {
        builder.HasNoKey().ToFunction("subscription_cancellation_scope");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<SubscriptionCancellationScopeResult> builder)
    {
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.RequestId)
            .HasColumnName("request_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.ShopName)
            .HasColumnName("shop_name")
            .HasColumnType("text");
        builder
            .Property(row => row.AppliedAt)
            .HasColumnName("applied_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.CoverageEndsAt)
            .HasColumnName("coverage_ends_at")
            .HasColumnType("timestamp with time zone");
    }
}
