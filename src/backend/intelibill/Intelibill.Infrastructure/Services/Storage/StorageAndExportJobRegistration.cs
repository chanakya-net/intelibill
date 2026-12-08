using Intelibill.Application.Common.Storage;
using Intelibill.Application.Features.Exports.Jobs;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Intelibill.Infrastructure.Services.Exports;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Storage;

internal static class StorageAndExportJobRegistration
{
    public static IServiceCollection AddStorageAndExportJobs(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<FileStorageOptions>()
            .Bind(configuration.GetSection(FileStorageOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<FileStorageOptions>, FileStorageOptionsValidator>();

        services.AddOptions<ExportJobOptions>()
            .Bind(configuration.GetSection(ExportJobOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<ITenantFileStore>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<FileStorageOptions>>();
            return string.Equals(
                options.Value.Provider,
                FileStorageOptions.AzureBlobProvider,
                StringComparison.Ordinal)
                ? new AzureBlobTenantFileStore(options)
                : new LocalFilesystemTenantFileStore(options);
        });

        services.AddScoped<IWorkerSessionScope, WorkerSessionScope>();
        services.AddScoped<IExportJobRepository, ExportJobRepository>();
        services.AddSingleton<IExportJobLimitPolicy, ExportJobLimitPolicy>();
        services.AddSingleton<ExportJobWakeupQueue>();
        services.AddSingleton<IExportJobWakeupSignal>(sp => sp.GetRequiredService<ExportJobWakeupQueue>());
        services.AddScoped<ExportJobClaimer>();
        services.AddScoped<ExportJobLeaseKeeper>();
        services.AddScoped<ExportJobTempArtifactWriter>();
        services.AddScoped<IExportJobRunner, ExportJobRunner>();
        services.AddScoped<ExportJobRetentionService>();
        services.AddHostedService<ExportJobWorker>();
        services.AddHostedService<ExportJobRetentionWorker>();

        return services;
    }
}
