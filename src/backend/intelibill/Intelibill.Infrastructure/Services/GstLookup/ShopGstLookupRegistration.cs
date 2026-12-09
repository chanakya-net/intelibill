using Intelibill.Application.Features.Shops.GstLookup;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.GstLookup;

internal static class ShopGstLookupRegistration
{
    internal static void AddShopGstLookup(IServiceCollection services)
    {
        services.AddHttpClient(ExternalShopGstLookupService.ClientName, (provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<HsnServiceOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Api-Key", options.ApiKey);
            client.Timeout = TimeSpan.FromSeconds(35);
            // The Finder adds a response envelope around its bounded upstream registration.
            client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        .RemoveAllLoggers();

        services.AddScoped<IExternalShopGstLookup, ExternalShopGstLookupService>();
        services.AddSingleton<IShopGstLookupDrafts, ShopGstLookupDraftCache>();
        services.AddScoped<IPartyGstLookupSnapshotRepository, PartyGstLookupSnapshotRepository>();
    }
}
