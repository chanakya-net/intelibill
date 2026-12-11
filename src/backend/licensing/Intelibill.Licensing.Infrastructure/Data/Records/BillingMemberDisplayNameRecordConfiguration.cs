using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class BillingMemberDisplayNameRecordConfiguration
    : IEntityTypeConfiguration<BillingMemberDisplayNameRecord>
{

    public void Configure(EntityTypeBuilder<BillingMemberDisplayNameRecord> builder)
    {
        builder.ToTable("billing_member_display_names", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.MemberId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<BillingMemberDisplayNameRecord> builder)
    {
        builder
            .Property(record => record.MemberId)
            .HasColumnName("member_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.DisplayName)
            .HasColumnName("display_name")
            .HasColumnType("character varying(80)")
            .HasMaxLength(80)
            .IsRequired(false);
    }
}
