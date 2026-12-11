using Intelibill.Licensing.Application.Trials;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Licensing.Infrastructure.Trials;

internal static class TrialRegistration
{
    internal static void AddShopTrials(this IServiceCollection services)
    {
        services.AddOptions<MerchantBillingVerificationOptions>(ShopTrialsV1.DeliverySection)
            .BindConfiguration(ShopTrialsV1.DeliverySection);
        services.AddSingleton<ITrialDeliveryVerifier, MerchantBillingDelegationVerifier>();
        services.TryAddKeyedSingleton<TimeProvider>(ShopTrialsV1.DeliverySection,
            (provider, _) => provider.GetRequiredService<TimeProvider>());
        services.AddScoped<ITrialExtensionStore, TrialExtensionStore>();
        services.AddScoped<ITrialStore, TrialStore>();
        services.AddScoped<ITrialPolicyReader, TrialPolicyReader>();
        // Wolverine builds dispatched handlers itself from their constructor; this is how they get the trial clock.
        services.AddScoped(provider =>
            new TrialDeliveryClock(provider.GetRequiredKeyedService<TimeProvider>(ShopTrialsV1.DeliverySection)));
    }
}
