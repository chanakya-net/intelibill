using System.Text.Json;
using HsnFinder.Api.Configuration;
using HsnFinder.Api.Models.Responses;
using Microsoft.Extensions.Options;

namespace HsnFinder.Api.Services.Gst;

public sealed class GstinApiGstProvider(GstProviderHttpClient client, IOptions<GstLookupSettings> settings) : IGstRegistrationProvider
{
    public async Task<GstLookupResult> LookupAsync(string gstin, GstLookupMode mode, CancellationToken cancellationToken)
    {
        var credentials = settings.Value.GstinApi;
        if (!credentials.HasUsableKey)
        {
            return GstLookupErrors.Unconfigured;
        }

        // This provider reads the GST network on every lookup. It has no separate refresh parameter.
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://www.gstinapi.in/v1/gstin/{gstin}?include=profile");
        request.Headers.Add("X-Api-Key", credentials.ApiKey);
        return await client.LookupAsync(request, gstin, ReadRegistration, cancellationToken);
    }

    private static GstRegistration? ReadRegistration(JsonElement payload, string gstin)
    {
        var record = payload.Property("data");
        if (payload.Property("success").ValueKind != JsonValueKind.True
            || !string.Equals(record.Text("gstin"), gstin, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return GstRegistrationJson.ReadCommonFields(record, gstin, nameof(GstLookupProvider.GstinApi)) with
        {
            Constitution = record.Text("business_constitution"),
            StateJurisdiction = record.Text("state_jurisdiction"),
            CentreJurisdiction = record.Text("centre_jurisdiction"),
            EInvoiceEnabled = record.Text("einvoice_status")?.ToUpperInvariant() switch
            {
                "YES" => true,
                "NO" => false,
                _ => null
            },
            IsTestData = payload.Property("test").ValueKind == JsonValueKind.True,
            Address = ReadAddress(record, gstin)
        };
    }

    private static GstAddress? ReadAddress(JsonElement record, string gstin)
    {
        var details = record.Property("address_details");
        var full = record.Text("address");
        var city = details.Text("city") ?? record.Text("city");
        var district = details.Text("district");
        var state = details.Text("state");
        var pincode = record.Text("pincode") ?? details.Text("pincode");

        if (full is null && city is null && district is null && state is null && pincode is null)
        {
            return null;
        }

        return new GstAddress(full, city, district, state, gstin[..2], pincode);
    }
}
