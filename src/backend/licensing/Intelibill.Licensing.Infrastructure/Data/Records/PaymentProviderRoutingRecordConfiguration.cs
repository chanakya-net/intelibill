using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaymentProviderRoutingRecordConfiguration
    : IEntityTypeConfiguration<PaymentProviderRoutingRecord>
{

    public void Configure(EntityTypeBuilder<PaymentProviderRoutingRecord> builder)
    {
        builder.ToTable("payment_provider_routing", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.Id);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaymentProviderRoutingRecord> builder)
    {
        builder
            .Property(record => record.Id)
            .HasColumnName("id")
            .HasColumnType("integer")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ProfileId)
            .HasColumnName("profile_id")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(false);
        builder
            .Property(record => record.Pin)
            .HasColumnName("pin")
            .HasColumnType("jsonb")
            .IsRequired(false);
    }
}
