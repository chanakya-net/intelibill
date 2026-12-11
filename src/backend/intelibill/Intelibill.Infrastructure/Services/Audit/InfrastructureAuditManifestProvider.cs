using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data.Audit;
using Intelibill.Infrastructure.Data.Records;

namespace Intelibill.Infrastructure.Services.Audit;

internal sealed partial class InfrastructureAuditManifestProvider : IAuditManifestProvider
{

    public void Configure(AuditManifestBuilder builder)
    {
        ConfigureFunctionResults(builder);
        ConfigureCapacityAndDelivery(builder);
        ConfigureDecisionAndReplay(builder);
        ConfigureConsentAndRegistration(builder);
        builder.NotAudited<AuditOutboxEntry>("Audit outbox queue; never audits itself.");
    }

    private static void ConfigureCapacityAndDelivery(AuditManifestBuilder builder)
    {
        builder.NotAudited<AppliedShopCapacityRecord>(
                "Licensing applied capacity projection; signed delivery receipt, not a merchant business action.");
        builder.NotAudited<AppliedShopReductionRecord>(
                "Licensing applied capacity projection; signed delivery receipt, not a merchant business action.");
        builder.NotAudited<CapacityReservationReceiptRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<CoverageExceptionConsentEventRecord>(
                "Billing consent idempotency receipt; the initiating merchant action owns its audit.");
        builder.NotAudited<CoverageReplacementActivationRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<CoverageReplacementConsentEventRecord>(
                "Billing consent idempotency receipt; the initiating merchant action owns its audit.");
        builder.NotAudited<CoverageSlotActivationRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<CoverageSlotConsentEventRecord>(
                "Billing consent idempotency receipt; the initiating merchant action owns its audit.");
        builder.NotAudited<CoverageTransferConsentEventRecord>(
                "Billing consent idempotency receipt; the initiating merchant action owns its audit.");
        builder.NotAudited<EntitlementMessageRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
    }

    private static void ConfigureDecisionAndReplay(AuditManifestBuilder builder)
    {
        builder.NotAudited<EntitlementOutboxRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<EntitlementReconciliationRequestRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<EntitlementRequestUseRecord>(
                "Signed request replay-protection cache; contains transport receipts, not business actions.");
        builder.NotAudited<EntitlementSnapshotInboxRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<MerchantCoverageExceptionActivationRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<MerchantCoverageExceptionCutoffRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<MerchantCoverageExceptionDecisionRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<MerchantTransferDecisionRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<RateLimitBucketRecord>(
                "Rate-limit counters; operational abuse protection, not a merchant business action.");
        builder.NotAudited<ReductionManifestPageRecord>(
                "Licensing reduction manifest inbox; signed transport projection, not a merchant business action.");
    }

    private static void ConfigureConsentAndRegistration(AuditManifestBuilder builder)
    {
        builder.NotAudited<ReductionManifestShopRecord>(
                "Licensing reduction manifest inbox; signed transport projection, not a merchant business action.");
        builder.NotAudited<ReductionReservationReceiptRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<ShopAffiliationConsentEventRecord>(
                "Billing consent idempotency receipt; the initiating merchant action owns its audit.");
        builder.NotAudited<ShopAffiliationDeliveryReceiptRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
        builder.NotAudited<ShopClosureConsentRecord>(
                "Billing consent idempotency receipt; the initiating merchant action owns its audit.");
        builder.NotAudited<ShopRegistrationOutboxRecord>(
                "Licensing shop registration projection and delivery outbox; the shop root owns its audit.");
        builder.NotAudited<ShopRegistrationRecord>(
                "Licensing shop registration projection and delivery outbox; the shop root owns its audit.");
        builder.NotAudited<ShopTrialConsentRecord>(
                "Billing consent idempotency receipt; the initiating merchant action owns its audit.");
        builder.NotAudited<ShopTrialReceiptRecord>(
                "Licensing transport, activation or decision receipt; the initiating business action owns its audit.");
    }
}
