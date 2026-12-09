using System.Net.Http.Headers;
using System.Text.Json;
using HsnFinder.Api.Configuration;
using HsnFinder.Api.Models.Responses;
using Microsoft.Extensions.Options;

namespace HsnFinder.Api.Services.Gst;

public sealed class IndiaCosGstProvider(GstProviderHttpClient client, IOptions<GstLookupSettings> settings) : IGstRegistrationProvider
{
    public async Task<GstLookupResult> LookupAsync(string gstin, GstLookupMode mode, CancellationToken cancellationToken)
    {
        var credentials = settings.Value.IndiaCos;
        if (!credentials.HasUsableKey)
        {
            return GstLookupErrors.Unconfigured;
        }

        var query = mode == GstLookupMode.Refresh ? "?refresh=true" : "";
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://indiacos.com/api/v1/gst/{gstin}{query}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials.ApiKey);
        return await client.LookupAsync(request, gstin, ReadRegistration, cancellationToken);
    }

    private static GstRegistration? ReadRegistration(JsonElement record, string gstin)
    {
        if (!string.Equals(record.Text("gstin"), gstin, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var jurisdiction = record.Property("jurisdiction");
        var address = record.Property("address");
        return GstRegistrationJson.ReadCommonFields(record, gstin, nameof(GstLookupProvider.IndiaCos)) with
        {
            Constitution = record.Text("constitution"),
            StateJurisdiction = jurisdiction.Text("state"),
            CentreJurisdiction = jurisdiction.Text("centre"),
            EInvoiceEnabled = record.Property("einvoice_enabled").ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            },
            Address = address.ValueKind == JsonValueKind.Object ? new GstAddress(
                address.Text("full"),
                address.Text("city"),
                address.Text("district"),
                address.Text("state"),
                gstin[..2],
                address.Text("pincode")) : null
        };
    }
}
