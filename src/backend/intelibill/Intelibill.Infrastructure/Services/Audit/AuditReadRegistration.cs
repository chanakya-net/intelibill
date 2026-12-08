using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

internal sealed class AuditReadConfiguration(IOptions<AuditOptions> options) : IAuditReadConfiguration
{
    public int SearchWindowDays => options.Value.SearchWindowDays;

    public bool IsArchiveEnabled =>
        !string.Equals(options.Value.Provider, AuditOptions.DisabledProvider, StringComparison.Ordinal);
}

internal static class AuditReadRegistration
{
    public static IServiceCollection AddAuditTrailReads(this IServiceCollection services)
    {
        services.AddSingleton<IAuditReadConfiguration, AuditReadConfiguration>();
        services.AddSingleton<AuditLogViewThrottle>();
        services.AddScoped<IAuditLogViewRecorder, AuditLogViewRecorder>();
        services.AddScoped<IAuditOutboxReader, AuditOutboxReader>();

        // Resolve provider from IOptions<AuditOptions> at service creation time so late
        // configuration overrides (e.g., WebApplicationFactory test hosts) are respected.
        services.AddSingleton<IAuditTableQueryService>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<AuditOptions>>();
            return IsDisabled(options.Value)
                ? new DisabledAuditTableQueryService()
                : new AuditTableQueryService(options);
        });

        services.AddSingleton<IAuditBlobReader>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<AuditOptions>>();
            return IsDisabled(options.Value)
                ? new DisabledAuditBlobReader()
                : new AuditBlobReader(options);
        });

        services.AddScoped<IAuditTableRebuilder>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<AuditOptions>>().Value;
            return IsDisabled(options)
                ? new DisabledAuditTableRebuilder()
                : new AuditTableRebuilder(
                    sp.GetRequiredService<IAuditBlobReader>(),
                    sp.GetRequiredService<IAuditSearchIndex>(),
                    sp.GetRequiredService<ILogger<AuditTableRebuilder>>());
        });

        return services;
    }

    private static bool IsDisabled(AuditOptions options) =>
        string.Equals(options.Provider, AuditOptions.DisabledProvider, StringComparison.Ordinal);
}
