using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Infrastructure.Extensions;

public static class ObservabilityServiceCollectionExtensions
{
#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    public static IServiceCollection AddObservabilityOptions(
        this IServiceCollection services,
        IConfiguration configuration)
#pragma warning restore IDE0060
    {
        services.AddOptions<ObservabilityOptions>()
            .BindConfiguration(ObservabilityOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<CircuitBreakerOptions>()
            .BindConfiguration(CircuitBreakerOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        return services;
    }
}
