using Intelibill.Licensing.Application.Grants;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Grants;

internal static class ComplimentaryGrantRegistration
{
    /// <summary>
    /// The grant handlers take <c>SubscriptionStatusClocks</c>: grants judge their dates against the same lifecycle
    /// clock status evaluations read (the application clock unless a test host fixes it); sessions and recent MFA use
    /// the application clock.
    /// </summary>
    internal static void AddComplimentaryGrants(this IServiceCollection services)
    {
        services.AddScoped<ComplimentaryGrantStore>();
        services.AddScoped<IComplimentaryGrantStore>(provider => provider.GetRequiredService<ComplimentaryGrantStore>());
    }
}
