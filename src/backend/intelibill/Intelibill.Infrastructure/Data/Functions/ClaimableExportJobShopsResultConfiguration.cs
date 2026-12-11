using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ClaimableExportJobShopsResultConfiguration
    : IEntityTypeConfiguration<ClaimableExportJobShopsResult>
{

    public void Configure(EntityTypeBuilder<ClaimableExportJobShopsResult> builder)
    {
        builder.HasNoKey().ToFunction("claimable_export_job_shops");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ClaimableExportJobShopsResult> builder)
    {
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
    }
}
