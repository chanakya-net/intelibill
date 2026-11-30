using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Infrastructure.Status;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Reporting;

internal static class AccessReportingRegistration
{
    /// <summary>Every reporting read evaluates on the keyed status clock and authorise on the application clock.</summary>
    internal static void AddAccessReporting(this IServiceCollection services)
    {
        services.AddScoped<IBillingLookupReader, BillingLookupReader>();
        services.AddScoped<BillingLookupQuery>();
        services.AddScoped(provider => new BillingLookupClock(
            provider.GetRequiredKeyedService<TimeProvider>(Intelibill.Shared.Contracts.V1.CheckoutOrdersV1.Policy)));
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
        services.AddScoped<IBillingMoneyReportReader, BillingMoneyReportReader>();
        services.AddScoped(provider => new BillingMoneyReportQuery(provider.GetRequiredService<ISubscriptionStatusStore>(),
            provider.GetRequiredService<IBillingMoneyReportReader>(), provider.GetRequiredService<IReportingCursorProtector>(),
            provider.GetRequiredKeyedService<TimeProvider>(SubscriptionStatusRegistration.ClockKey),
            provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IInvoiceIssuanceTargetPolicy, InvoiceIssuanceTarget>();
        services.AddScoped<IFinanceAttentionReader, FinanceAttentionReader>();
        services.AddScoped(provider => new FinanceAttentionQuery(
            provider.GetRequiredService<ISubscriptionStatusStore>(),
            provider.GetRequiredService<IFinanceAttentionReader>(),
            provider.GetRequiredService<IInvoiceIssuanceTargetPolicy>(),
            provider.GetRequiredService<IReportingCursorProtector>(),
            provider.GetRequiredKeyedService<TimeProvider>(SubscriptionStatusRegistration.ClockKey),
            provider.GetRequiredService<TimeProvider>()));
        services.AddScoped<IAccessAttentionReader, AccessAttentionReader>();
        services.AddScoped(provider => new AccessAttentionQuery(
            provider.GetRequiredService<ISubscriptionStatusStore>(),
            provider.GetRequiredService<IAccessAttentionReader>(),
            provider.GetRequiredService<IReportingCursorProtector>(),
            provider.GetRequiredKeyedService<TimeProvider>(SubscriptionStatusRegistration.ClockKey),
            provider.GetRequiredService<TimeProvider>()));
    }
}
