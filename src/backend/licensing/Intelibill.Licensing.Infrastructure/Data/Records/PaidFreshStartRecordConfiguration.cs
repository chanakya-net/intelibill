using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class PaidFreshStartRecordConfiguration
    : IEntityTypeConfiguration<PaidFreshStartRecord>
{

    public void Configure(EntityTypeBuilder<PaidFreshStartRecord> builder)
    {
        builder.ToTable("paid_fresh_starts", table => table.ExcludeFromMigrations());
        builder.HasKey(record => new { record.AccountId, record.OrderId });
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<PaidFreshStartRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.OrderId)
            .HasColumnName("order_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Kind)
            .HasColumnName("kind")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.EffectiveAt)
            .HasColumnName("effective_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.ReadyAt)
            .HasColumnName("ready_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.AccountRevision)
            .HasColumnName("account_revision")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.ReleasedRevision)
            .HasColumnName("released_revision")
            .HasColumnType("bigint")
            .IsRequired(false);
        builder
            .Property(record => record.UpstreamVerifiedAt)
            .HasColumnName("upstream_verified_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
