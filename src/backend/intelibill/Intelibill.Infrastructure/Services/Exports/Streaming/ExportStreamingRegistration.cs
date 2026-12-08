using Intelibill.Application.Features.Exports.Jobs;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Infrastructure.Services.Exports.Streaming;

internal static class ExportStreamingRegistration
{
    public static IServiceCollection AddExportStreamingProducers(this IServiceCollection services)
    {
        services.AddScoped<IExportStreamingProducer, SalesExportStreamingProducer>();
        services.AddScoped<IExportStreamingProducer, ProfitLossExportStreamingProducer>();
        services.AddScoped<IExportStreamingProducer, TallyExportStreamingProducer>();
        services.AddScoped<IExportStreamingProducer, TallyBatchExportStreamingProducer>();
        services.AddScoped<IExportStreamingProducer, TallyOpeningBalancesExportStreamingProducer>();
        services.AddScoped<IExportStreamingProducer, Gstr1ExportStreamingProducer>();
        services.AddScoped<IExportStreamingProducer, Gstr2bExportStreamingProducer>();
        services.AddScoped<IExportStreamingProducer, Gstr3bExportStreamingProducer>();
        services.AddScoped<IExportStreamingProducer, AuditSearchExportStreamingProducer>();
        return services;
    }
}
