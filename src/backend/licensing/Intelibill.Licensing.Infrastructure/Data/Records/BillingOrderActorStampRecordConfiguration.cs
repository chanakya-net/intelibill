using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingOrderActorStampRecordConfiguration
    : IEntityTypeConfiguration<BillingOrderActorStampRecord>
{

    public void Configure(EntityTypeBuilder<BillingOrderActorStampRecord> builder)
    {
        builder.ToTable("billing_order_actor_stamps", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.ActorId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingOrderActorStampRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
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
