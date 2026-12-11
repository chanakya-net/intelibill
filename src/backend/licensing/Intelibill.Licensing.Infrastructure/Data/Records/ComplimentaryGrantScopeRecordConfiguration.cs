using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Records;

internal sealed class ComplimentaryGrantScopeRecordConfiguration
    : IEntityTypeConfiguration<ComplimentaryGrantScopeRecord>
{

    public void Configure(EntityTypeBuilder<ComplimentaryGrantScopeRecord> builder)
    {
        builder.ToTable("complimentary_grant_scopes", table => table.ExcludeFromMigrations());
        builder.HasKey(record => record.AccountId);
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<ComplimentaryGrantScopeRecord> builder)
    {
        builder
            .Property(record => record.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid")
            .ValueGeneratedNever()
            .IsRequired(true);
        builder
            .Property(record => record.Revision)
            .HasColumnName("revision")
            .HasColumnType("bigint")
            .IsRequired(true);
    }
}
