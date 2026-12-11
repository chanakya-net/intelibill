using HsnFinder.Api.Services.Gst;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace HsnFinder.Api.Configuration;

public static class GstLookupServiceCollectionExtensions
{
#pragma warning disable CA1062 // An explicit null guard on configuration would change exception behavior.
    public static IServiceCollection AddGstLookup(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GstLookupSettings>()
            .Bind(configuration.GetSection("GstLookup"))
            .Validate(settings => Enum.IsDefined(settings.Provider), "GstLookup:Provider must select IndiaCos or GstinApi.")
            .ValidateOnStart();

        services.AddHttpClient<GstProviderHttpClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
                client.MaxResponseContentBufferSize = 4 * 1024 * 1024;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();

        services.AddKeyedScoped<IGstRegistrationProvider, IndiaCosGstProvider>(GstLookupProvider.IndiaCos);
        services.AddKeyedScoped<IGstRegistrationProvider, GstinApiGstProvider>(GstLookupProvider.GstinApi);
        services.AddScoped(sp => sp.GetRequiredKeyedService<IGstRegistrationProvider>(
            sp.GetRequiredService<IOptions<GstLookupSettings>>().Value.Provider));

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<GstRegistrationCache>();
        services.AddScoped<GstLookupService>();

        return services;
    }
#pragma warning restore CA1062
}
