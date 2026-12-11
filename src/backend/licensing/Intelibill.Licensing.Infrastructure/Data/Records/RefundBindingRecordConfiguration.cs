using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class RefundBindingRecordConfiguration
    : IEntityTypeConfiguration<RefundBindingRecord>
{

    public void Configure(EntityTypeBuilder<RefundBindingRecord> builder)
    {
        builder.ToTable("refund_bindings", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReservationId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<RefundBindingRecord> builder)
    {
        builder
            .Property(record => record.ReservationId)
            .HasColumnName("reservation_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ProviderId)
            .HasColumnName("provider_id")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ProviderAccountId)
            .HasColumnName("provider_account_id")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Environment)
            .HasColumnName("environment")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.Reference)
            .HasColumnName("reference")
            .HasColumnType("text")
            .IsRequired(true);
    }
}
