using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ComplimentaryGrantRecordConfiguration
    : IEntityTypeConfiguration<ComplimentaryGrantRecord>
{

    public void Configure(EntityTypeBuilder<ComplimentaryGrantRecord> builder)
    {
        builder.ToTable("complimentary_grants", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.GrantId);
        ConfigureColumns1(builder);
        ConfigureColumns2(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ComplimentaryGrantRecord> builder)
    {
        ConfigureColumns1Fields1(builder);
        ConfigureColumns1Fields2(builder);
        ConfigureColumns1Fields3(builder);
    }

    private static void ConfigureColumns2(EntityTypeBuilder<ComplimentaryGrantRecord> builder)
    {
        builder
            .Property(record => record.BusinessReference)
            .HasColumnName("business_reference")
            .HasColumnType("text")
            .HasDefaultValueSql("random_billing_reference('GRT'::text)")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields1(EntityTypeBuilder<ComplimentaryGrantRecord> builder)
    {
        builder
            .Property(record => record.GrantId)
            .HasColumnName("grant_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.TermId)
            .HasColumnName("term_id")
            .HasColumnType("uuid")
            .IsRequired(true);
        builder
            .Property(record => record.Basis)
            .HasColumnName("basis")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.StartsAt)
            .HasColumnName("starts_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields2(EntityTypeBuilder<ComplimentaryGrantRecord> builder)
    {
        builder
            .Property(record => record.EndsAt)
            .HasColumnName("ends_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
        builder
            .Property(record => record.CoverageMode)
            .HasColumnName("coverage_mode")
            .HasColumnType("text")
            .IsRequired(true);
        builder
            .Property(record => record.ShopCapacity)
            .HasColumnName("shop_capacity")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.MemberAllowance)
            .HasColumnName("member_allowance")
            .HasColumnType("integer")
            .IsRequired(true);
        builder
            .Property(record => record.PolicyVersion)
            .HasColumnName("policy_version")
            .HasColumnType("text")
            .IsRequired(true);
    }

    private static void ConfigureColumns1Fields3(EntityTypeBuilder<ComplimentaryGrantRecord> builder)
    {
        builder
            .Property(record => record.GrantedVersion)
            .HasColumnName("granted_version")
            .HasColumnType("bigint")
            .IsRequired(true);
        builder
            .Property(record => record.RecordedAt)
            .HasColumnName("recorded_at")
            .HasColumnType("timestamp with time zone")
            .IsRequired(true);
    }
}
