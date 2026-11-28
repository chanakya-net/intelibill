using Intelibill.Licensing.Infrastructure.Reporting;
using Intelibill.Licensing.Infrastructure.Payments;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Coverage;
using Intelibill.Licensing.Infrastructure.Grants;
using Intelibill.Licensing.Infrastructure.Notifications;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Licensing.Infrastructure.Trials;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Billing;

internal static class BillingDelegationRegistration
{
    internal static void AddBillingDelegation(this IServiceCollection services)
    {
        services.AddOptions<MerchantBillingVerificationOptions>().BindConfiguration(MerchantBillingVerificationOptions.Section);
        services.AddOptions<MerchantBillingVerificationOptions>(ShopAffiliationDeliveryV1.Section)
            .BindConfiguration(ShopAffiliationDeliveryV1.Section);
        services.AddSingleton<IShopAffiliationDeliveryVerifier, MerchantBillingDelegationVerifier>();
        services.AddSingleton<IMerchantBillingDelegationVerifier, MerchantBillingDelegationVerifier>();
        services.AddScoped<IBillingDelegationAccess, PostgresBillingDelegationAccess>();
        services.AddScoped<IBillingAccountStore, BillingAccountStore>();
        services.AddScoped<IShopAffiliationStore, ShopAffiliationStore>();
        services.AddScoped<ShopAffiliationHandlers>();
        services.AddScoped<ICoverageSlotAssignmentStore, CoverageSlotAssignmentStore>();
        services.AddScoped<AssignUnusedCoverageSlotHandler>();
        services.AddScoped<ICoverageReplacementStore, CoverageReplacementStore>();
        services.AddScoped<ScheduleCoverageReplacementHandler>();
        services.AddScoped<ICoverageReplacementExceptionStore, CoverageReplacementExceptionStore>();
        services.AddScoped<RequestCoverageReplacementExceptionHandler>();
        services.AddScoped(provider => new ApproveCoverageReplacementHandler(
            provider.GetRequiredService<ICoverageReplacementExceptionStore>(),
            provider.GetRequiredKeyedService<TimeProvider>(SubscriptionStatusRegistration.ClockKey),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<CoverageTransferStore>();
        services.AddScoped<ICoverageTransferApprovalStore>(provider => provider.GetRequiredService<CoverageTransferStore>());
        services.AddScoped<ApproveCoverageTransferHandler>();
        services.AddScoped<ICoverageTransferStore>(provider => provider.GetRequiredService<CoverageTransferStore>());
        services.AddScoped<ICoverageTransferReviewStore>(provider => provider.GetRequiredService<CoverageTransferStore>());
        services.AddScoped<IMerchantCoverageTransferAuthority, MerchantCoverageTransferAuthorityClient>();
        services.AddScoped<RequestCoverageTransferHandler>();
        services.AddScoped<CoverageTransferConsentHandler>();
        services.AddScoped<CoverageTransferAuthority>();
        services.AddScoped<IBillingInvitationStore, BillingInvitationStore>();
        services.AddScoped<BillingInvitationSecrets>();
        services.AddScoped<BillingInvitationHandlers>();
        services.AddScoped<IBillingOwnershipTransferStore, BillingOwnershipTransferStore>();
        services.AddScoped<TransferBillingOwnershipHandler>();
        services.AddScoped<IBillingMemberRemovalStore, BillingMemberRemovalStore>();
        services.AddScoped<RemoveBillingManagerHandler>();
        // Registered with their ports: the bootstrap CLI host validates its graph without billing.
        services.AddScoped<CreateBillingAccountHandler>();
        services.AddScoped<ListBillingAccountsHandler>();
        services.TryAddScoped<IBillingAccountDelegationAuthority, BillingAccountMembershipAuthority>();
        services.AddSubscriptionStatus();
        services.AddAccessReporting();
        services.AddCheckout();
        services.AddShopTrials();
        services.AddEntitlementDelivery();
        services.AddComplimentaryGrants();
        services.AddLicenseNotifications();
    }
}
