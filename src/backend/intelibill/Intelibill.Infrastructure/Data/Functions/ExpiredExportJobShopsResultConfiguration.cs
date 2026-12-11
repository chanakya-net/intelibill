using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class ExpiredExportJobShopsResultConfiguration
    : IEntityTypeConfiguration<ExpiredExportJobShopsResult>
{

    public void Configure(EntityTypeBuilder<ExpiredExportJobShopsResult> builder)
    {
        builder.HasNoKey().ToFunction("expired_export_job_shops");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ExpiredExportJobShopsResult> builder)
    {
        builder
            .Property(row => row.ShopId)
            .HasColumnName("shop_id")
            .HasColumnType("uuid");
    }
}
