using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class EntitlementRequestUseRecordConfiguration
    : IEntityTypeConfiguration<EntitlementRequestUseRecord>
{

    public void Configure(EntityTypeBuilder<EntitlementRequestUseRecord> builder)
    {
        builder.ToTable("entitlement_request_uses", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ReplayId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<EntitlementRequestUseRecord> builder)
    {
        builder
            .Property(record => record.ReplayId)
            .HasColumnName("replay_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.ExpiresAt)
            .HasColumnName("expires_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
