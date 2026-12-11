using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Licensing.Infrastructure.Data.Functions;

internal sealed class DueTransferApplicationsResultConfiguration
    : IEntityTypeConfiguration<DueTransferApplicationsResult>
{

    public void Configure(EntityTypeBuilder<DueTransferApplicationsResult> builder)
    {
        builder.HasNoKey().ToFunction("due_transfer_applications");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<DueTransferApplicationsResult> builder)
    {
        builder
            .Property(row => row.SourceAccountId)
            .HasColumnName("source_account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.DestinationAccountId)
            .HasColumnName("destination_account_id")
            .HasColumnType("uuid");
        builder
            .Property(row => row.TransferId)
            .HasColumnName("transfer_id")
            .HasColumnType("uuid");
    }
}
