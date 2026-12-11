using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data.Functions;
using Intelibill.Infrastructure.Data.Views;

namespace Intelibill.Infrastructure.Services.Audit;

internal sealed partial class InfrastructureAuditManifestProvider
{

    private static void ConfigureFunctionResults(AuditManifestBuilder builder)
    {
        builder.NotAudited<MerchantEntitlementBindingsView>(
                "Read-only affiliation view; source consent events have their own immutable receipt audit.");
        builder.NotAudited<AuditOutboxPendingShopsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<CoverageTransferShopInspectResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<PendingShopEnforcementActivationsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<ExceptionFenceInspectResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<ReductionObserveShopsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<ReductionFenceShopsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<MerchantLicenceProofIssuanceResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<DueMerchantEntitlementReconciliationResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<PendingShopAffiliationDecisionsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<PendingShopTrialConsentsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<ExpiredExportJobShopsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<ClaimableExportJobShopsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
        builder.NotAudited<ClaimableGstCatalogueScanShopsResult>(
                "Read-only privileged function result; never persisted or audited as a merchant business action.");
    }
}
