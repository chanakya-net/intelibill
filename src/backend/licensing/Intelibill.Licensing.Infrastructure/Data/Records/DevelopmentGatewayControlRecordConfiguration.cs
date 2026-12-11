using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class DevelopmentGatewayControlRecordConfiguration
    : IEntityTypeConfiguration<DevelopmentGatewayControlRecord>
{

    public void Configure(EntityTypeBuilder<DevelopmentGatewayControlRecord> builder)
    {
        builder.ToTable("development_gateway_controls", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ProviderOrderReference);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DevelopmentGatewayControlRecord> builder)
    {
        builder
            .Property(record => record.ProviderOrderReference)
            .HasColumnName("provider_order_reference")
            .HasColumnType("character varying(120)")
            .ValueGeneratedNever()
            .HasMaxLength(120)
            .IsRequired(true);
        builder
            .Property(record => record.Outcome)
            .HasColumnName("outcome")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.CaptureAt)
            .HasColumnName("capture_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(false);
    }
}
