using Microsoft.EntityFrameworkCore;
using Intelibill.Infrastructure.Data.Functions;

namespace Intelibill.Infrastructure.Data;

public partial class ApplicationDbContext
{

    [DbFunction("merchant_licence_proof_issuance", "public")]
    internal IQueryable<MerchantLicenceProofIssuanceResult> MerchantLicenceProofIssuance(
        Guid? argument0) => FromExpression(() => MerchantLicenceProofIssuance(argument0));
}
