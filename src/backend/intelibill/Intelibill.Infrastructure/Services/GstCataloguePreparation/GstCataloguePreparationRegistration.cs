using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Repositories;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Infrastructure.Services.GstCataloguePreparation;

internal static class GstCataloguePreparationRegistration
{
    internal static IServiceCollection AddGstCataloguePreparation(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<GstCatalogueScanOptions>()
            .Bind(configuration.GetSection(GstCatalogueScanOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<IGstCataloguePreparationRepository, GstCataloguePreparationRepository>();
        services.AddSingleton<IGstCatalogueScanSignal, GstCatalogueScanSignal>();
        services.AddScoped<GstCatalogueLookupClient>();
        services.AddScoped<GstCatalogueScanClaimer>();
        services.AddScoped<GstCatalogueScanRunner>();
        services.AddHostedService<GstCatalogueScanWorker>();
        return services;
    }
}
