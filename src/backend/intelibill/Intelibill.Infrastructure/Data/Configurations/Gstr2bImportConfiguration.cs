using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class Gstr2bImportConfiguration : IEntityTypeConfiguration<Gstr2bImport>
{
    public void Configure(EntityTypeBuilder<Gstr2bImport> builder)
    {
        builder.ToTable("gstr2b_imports", table =>
        {
            table.HasCheckConstraint("ck_gstr2b_import_version", "import_version > 0 AND document_count BETWEEN 0 AND 20000");
            table.HasCheckConstraint("ck_gstr2b_import_current", "is_current = (superseded_at IS NULL)");
            table.HasCheckConstraint("ck_gstr2b_import_format", "source_format IN (1, 2)");
            table.HasCheckConstraint("ck_gstr2b_import_hash", "content_sha256 ~ '^[0-9a-fA-F]{64}$'");
            table.HasCheckConstraint("ck_gstr2b_import_month", Gstr2bDbFields.MonthCheck);
        });
        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).ValueGeneratedNever();
        builder.Property(item => item.RecipientGstin).HasMaxLength(Gstin.Length);
        builder.Property(item => item.ReturnPeriodValue).HasColumnName("return_period");
        builder.Property(item => item.SchemaVersion).HasMaxLength(20);
        builder.Property(item => item.ContentSha256).HasMaxLength(64);
        // jsonb would canonicalize the archived text and invalidate the original content hash.
        builder.Property(item => item.RawDocument).HasColumnType("text");
        builder.Property(item => item.TotalTaxable).HasPrecision(24, 2);
        builder.Property(item => item.TotalIgst).HasPrecision(24, 2);
        builder.Property(item => item.TotalCgst).HasPrecision(24, 2);
        builder.Property(item => item.TotalSgst).HasPrecision(24, 2);
        builder.Property(item => item.TotalCess).HasPrecision(24, 2);

        builder.HasAlternateKey(item => new { item.Id, item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .HasName("ak_gstr2b_import_scope");
        builder.HasIndex(item => new { item.ShopId, item.RecipientGstin, item.ReturnPeriodValue, item.ImportVersion })
            .IsUnique().HasDatabaseName("ux_gstr2b_import_version");
        builder.HasIndex(item => new { item.ShopId, item.RecipientGstin, item.ReturnPeriodValue })
            .IsUnique().HasFilter("is_current").HasDatabaseName("ux_gstr2b_import_current");
        builder.HasOne<Shop>().WithMany().HasForeignKey(item => item.ShopId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal static class Gstr2bDbFields
{
    internal const string MonthCheck = "return_period BETWEEN 201707 AND 999912 AND return_period % 100 BETWEEN 1 AND 12";
    internal static Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<GstReturnMonth, int> ReturnMonth { get; }
        = new(month => month.Value, value => new GstReturnMonth(value));
}
