using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class DueNoticeEmailCandidatesResultConfiguration
    : IEntityTypeConfiguration<DueNoticeEmailCandidatesResult>
{

    public void Configure(EntityTypeBuilder<DueNoticeEmailCandidatesResult> builder)
    {
        builder.HasNoKey().ToFunction("due_notice_email_candidates");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DueNoticeEmailCandidatesResult> builder)
    {
        builder
            .Property(row => row.Id)
            .HasColumnName("id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.AccountId)
            .HasColumnName("account_id")
            .HasColumnType("uuid");
    }
}
