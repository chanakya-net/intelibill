using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class HsnCacheConfiguration : IEntityTypeConfiguration<HsnCache>
{
    public void Configure(EntityTypeBuilder<HsnCache> builder)
    {
        builder.ToTable("hsn_cache");

        builder.HasKey(h => h.Id);

        builder.Property(h => h.ProductName)
            .IsRequired()
            .HasMaxLength(HsnCache.MaxProductNameLength);

        builder.OwnsMany(h => h.Suggestions, suggestions =>
        {
            suggestions.ToJson();
            suggestions.Property(s => s.HsnCode).IsRequired();
            suggestions.Property(s => s.GstRate).IsRequired();
        });

        builder.Property(h => h.CachedAt)
            .IsRequired();

        builder.HasIndex(h => h.ProductName);
    }
}
