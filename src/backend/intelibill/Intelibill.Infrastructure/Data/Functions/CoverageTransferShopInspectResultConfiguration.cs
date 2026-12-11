using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class CoverageTransferShopInspectResultConfiguration
    : IEntityTypeConfiguration<CoverageTransferShopInspectResult>
{

    public void Configure(EntityTypeBuilder<CoverageTransferShopInspectResult> builder)
    {
        builder.HasNoKey().ToFunction("coverage_transfer_shop_inspect");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<CoverageTransferShopInspectResult> builder)
    {
        builder
            .Property(row => row.Reason)
            .HasColumnName("reason")
            .HasColumnType("text");
        builder
            .Property(row => row.PermitCount)
            .HasColumnName("permit_count")
            .HasColumnType("integer");
        builder
            .Property(row => row.MaxPermitValidUntil)
            .HasColumnName("max_permit_valid_until")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.PermitDigest)
            .HasColumnName("permit_digest")
            .HasColumnType("text");
    }
}
