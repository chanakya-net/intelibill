using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class MerchantLicenceProofIssuanceResultConfiguration
    : IEntityTypeConfiguration<MerchantLicenceProofIssuanceResult>
{

    public void Configure(EntityTypeBuilder<MerchantLicenceProofIssuanceResult> builder)
    {
        builder.HasNoKey().ToFunction("merchant_licence_proof_issuance");
        ConfigureColumns1(builder);
    }

    private static void ConfigureColumns1(EntityTypeBuilder<MerchantLicenceProofIssuanceResult> builder)
    {
        builder
            .Property(row => row.ShopIssuedAt)
            .HasColumnName("shop_issued_at")
            .HasColumnType("timestamp with time zone");
        builder
            .Property(row => row.AccountIssuedAt)
            .HasColumnName("account_issued_at")
            .HasColumnType("timestamp with time zone");
    }
}
