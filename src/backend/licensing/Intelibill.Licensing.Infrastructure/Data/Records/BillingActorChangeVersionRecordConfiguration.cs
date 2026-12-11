using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingActorChangeVersionRecordConfiguration
    : IEntityTypeConfiguration<BillingActorChangeVersionRecord>
{

    public void Configure(EntityTypeBuilder<BillingActorChangeVersionRecord> builder)
    {
        builder.ToTable("billing_actor_change_versions", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.ActorId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingActorChangeVersionRecord> builder)
    {
        builder
            .Property(record => record.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Stamp)
            .HasColumnName("stamp")
            .HasColumnType("uuid")
            .IsRequired(true);
    }
}
