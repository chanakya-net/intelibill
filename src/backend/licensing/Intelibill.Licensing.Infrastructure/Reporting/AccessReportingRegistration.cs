using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Infrastructure.Status;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Reporting;

internal static class AccessReportingRegistration
{
    /// <summary>Both reporting reads evaluate on the keyed status clock and authorise on the application clock.</summary>
    internal static void AddAccessReporting(this IServiceCollection services)
    {
        services.AddScoped<IAccessReportingReader, AccessReportingReader>();
        services.AddSingleton<IReportingCursorProtector, ReportingCursorProtector>();
        services.AddScoped(provider => new AccessOverviewQuery(provider.GetRequiredService<ISubscriptionStatusStore>(),
            provider.GetRequiredService<IAccessReportingReader>(), provider.GetRequiredService<ISubscriptionAccessFactsReader>(),
            provider.GetRequiredService<IEntitlementSynchronizationReader>(), provider.GetRequiredService<IReportingCursorProtector>(),
            provider.GetRequiredKeyedService<TimeProvider>(SubscriptionStatusRegistration.ClockKey),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped(provider => new AccountTimelineQuery(provider.GetRequiredService<ISubscriptionStatusStore>(),
            provider.GetRequiredService<IAccessReportingReader>(), provider.GetRequiredService<IReportingCursorProtector>(),
            provider.GetRequiredKeyedService<TimeProvider>(SubscriptionStatusRegistration.ClockKey),
            provider.GetRequiredService<TimeProvider>()));
    }
}
