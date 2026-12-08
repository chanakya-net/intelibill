using Intelibill.Application.Common.Audit;
using Intelibill.Infrastructure.Data.Interceptors;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Audit;

internal static class AuditRegistration
{
    public static IServiceCollection AddAuditTrail(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<AuditOptions>()
            .Bind(configuration.GetSection(AuditOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AuditOptions>, AuditOptionsValidator>();

        services.AddSingleton<AuditMetrics>();
        services.AddSingleton<IAuditFieldDropReporter>(sp => sp.GetRequiredService<AuditMetrics>());
        services.AddAuditCapture();

        services.AddScoped<IInterceptor, AuditCaptureInterceptor>();
        services.AddScoped<IAuditOutboxWriter, AuditOutboxWriter>();
        services.AddScoped<AuditOutboxRepository>();
        services.AddScoped<IAuditOutboxStore, PostgresAuditOutboxStore>();

        var configuredProvider = configuration
            .GetSection(AuditOptions.SectionName)
            .Get<AuditOptions>()?.Provider;

        if (!string.Equals(configuredProvider, AuditOptions.DisabledProvider, StringComparison.Ordinal))
        {
            services.AddSingleton<IAuditArchive, AuditBlobArchive>();
            services.AddSingleton<IAuditSearchIndex, AuditTableIndex>();
            services.AddScoped<AuditShipper>();
            services.AddHostedService<AuditShipperWorker>();
        }

        return services;
    }
}
