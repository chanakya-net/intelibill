using Intelibill.Licensing.Application.Reporting;
using Intelibill.Licensing.Application.Status;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Reporting;

internal static class AccessReportingRegistration
{
    /// <summary>
    /// Every reporting read evaluates on the keyed status clock and authorises on the application clock, through
    /// <see cref="SubscriptionStatusClocks"/>.
    /// </summary>
    internal static void AddAccessReporting(this IServiceCollection services)
    {
        services.AddScoped<IBillingLookupReader, BillingLookupReader>();
        services.AddScoped(provider => new FinanceRevisionOperation(
            provider.GetRequiredService<ISubscriptionStatusStore>(),
            provider.GetRequiredService<IBillingLookupReader>(),
            provider.GetRequiredService<Application.ApplicationClock>()));
        services.AddScoped(provider => new BillingLookupClock(
            provider.GetRequiredKeyedService<TimeProvider>(Intelibill.Shared.Contracts.V1.CheckoutOrdersV1.Policy)));
        services.AddScoped<IAccessReportingReader, AccessReportingReader>();
        services.AddSingleton<IReportingCursorProtector, ReportingCursorProtector>();
        // Wolverine builds dispatched handlers itself from their constructor; these wrappers keep the singletons they
        // need located from the message's scope.
        services.AddScoped(provider => new ReportingCursors(provider.GetRequiredService<IReportingCursorProtector>()));
        services.AddScoped<IBillingMoneyReportReader, BillingMoneyReportReader>();
        services.AddSingleton<IInvoiceIssuanceTargetPolicy, InvoiceIssuanceTarget>();
        services.AddScoped(provider => new InvoiceIssuanceTargets(provider.GetRequiredService<IInvoiceIssuanceTargetPolicy>()));
        services.AddScoped<IFinanceAttentionReader, FinanceAttentionReader>();
        services.AddScoped<IAccessAttentionReader, AccessAttentionReader>();
    }
}
