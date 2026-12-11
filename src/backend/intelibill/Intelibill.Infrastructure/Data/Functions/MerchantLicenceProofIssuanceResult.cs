namespace Intelibill.Infrastructure.Data.Functions;

internal sealed class MerchantLicenceProofIssuanceResult
{
    public DateTimeOffset? ShopIssuedAt { get; set; }
    public DateTimeOffset? AccountIssuedAt { get; set; }
}
