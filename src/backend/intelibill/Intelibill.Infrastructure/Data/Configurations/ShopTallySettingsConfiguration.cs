using Intelibill.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Configurations;

internal sealed class ShopTallySettingsConfiguration : IEntityTypeConfiguration<ShopTallySettings>
{
    public void Configure(EntityTypeBuilder<ShopTallySettings> builder)
    {
        builder.ToTable("shop_tally_settings", table =>
        {
            table.HasCheckConstraint("ck_shop_tally_settings_version", "version >= 0");
            table.HasCheckConstraint(
                "ck_shop_tally_settings_audit",
                "(updated_at IS NULL) = (updated_by_user_id IS NULL)");
        });

        builder.HasKey(settings => settings.ShopId);
        builder.Property(settings => settings.CompanyName)
            .HasMaxLength(ShopTallySettings.MaxCompanyNameLength);
        builder.Property(settings => settings.Version)
            .IsConcurrencyToken();

        builder.HasOne<Shop>()
            .WithMany()
            .HasForeignKey(settings => settings.ShopId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ShopMembership>()
            .WithMany()
            .HasPrincipalKey(membership => new { membership.ShopId, membership.UserId })
            .HasForeignKey(settings => new { settings.ShopId, UserId = settings.UpdatedByUserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
