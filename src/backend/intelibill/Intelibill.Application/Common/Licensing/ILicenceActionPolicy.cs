using Intelibill.Domain.Policies;
using Intelibill.Domain.Entities;

namespace Intelibill.Application.Common.Licensing;

public interface ILicenceActionPolicy
{
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    /// <param name="activationPending">
    /// The verified head names an assigned slot whose live member check has not succeeded for this shop yet.
    /// </param>
    LicenceDecision Decide(LicenceAction action, ShopLicenseState? shop, AccountLicenseRestriction? account,
        LicenseProofIssuance? proofs, DateTimeOffset now, bool activationPending = false,
        bool enforcementEnabled = false);
#pragma warning restore IB1004
}
