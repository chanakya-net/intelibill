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

        services.AddScoped<IIdentityAuditRecorder>(sp => sp.GetRequiredService<AuditStagingBuffer>());
        services.AddScoped<IInterceptor, AuditCaptureInterceptor>();
        services.AddScoped<IAuditOutboxWriter, AuditOutboxWriter>();
        services.AddScoped<IIdentityAuditOutboxWriter, IdentityAuditOutboxWriter>();
        services.AddScoped<AuditOutboxRepository>();
        services.AddScoped<IdentityAuditOutboxRepository>();
        services.AddScoped<IAuditOutboxStore, PostgresAuditOutboxStore>();
        services.AddScoped<IIdentityAuditOutboxStore, PostgresIdentityAuditOutboxStore>();

        var configuredProvider = configuration
            .GetSection(AuditOptions.SectionName)
            .Get<AuditOptions>()?.Provider;

        if (!string.Equals(configuredProvider, AuditOptions.DisabledProvider, StringComparison.Ordinal))
        {
            services.AddSingleton<AuditBlobArchive>();
            services.AddSingleton<IAuditArchive>(sp => sp.GetRequiredService<AuditBlobArchive>());
            services.AddSingleton<IIdentityAuditArchive>(sp => sp.GetRequiredService<AuditBlobArchive>());
            services.AddSingleton<IAuditSearchIndex, AuditTableIndex>();
            services.AddScoped<AuditShipper>();
            services.AddScoped<IdentityAuditShipper>();
            services.AddHostedService<AuditShipperWorker>();
        }

        return services;
    }
}
