using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Shops.GstLookup;
using OpenTelemetry;

namespace Intelibill.Infrastructure.Services.GstLookup;

internal sealed class ExternalShopGstLookupService(IHttpClientFactory httpClients, TimeProvider timeProvider) : IExternalShopGstLookup
{
    internal const string ClientName = "ShopGstLookup";
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public async Task<ErrorOr<ExternalShopGstLookup>> LookupAsync(string gstin, CancellationToken ct)
    {
        try
        {
            // The request path contains a PAN-bearing GSTIN. Keep it out of exported client spans.
            using var instrumentation = SuppressInstrumentationScope.Begin();
            using var client = httpClients.CreateClient(ClientName);
            using var response = await client.GetAsync($"/api/v1/gst/{gstin}", ct);
            switch (response.StatusCode)
            {
                case HttpStatusCode.Accepted:
                    return new ExternalShopGstLookup.Pending(RetryAfterSeconds(response.Headers.RetryAfter));
                case HttpStatusCode.NotFound:
                    return Errors.Shop.GstLookupNotFound;
                case HttpStatusCode.BadRequest:
                    return Errors.Shop.GstLookupInvalidGstin;
                case HttpStatusCode.OK:
                    return await ReadRegistrationAsync(response, gstin, ct);
                default:
                    return Errors.Shop.GstLookupUnavailable;
            }
        }
        catch (HttpRequestException)
        {
            return Errors.Shop.GstLookupUnavailable;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Errors.Shop.GstLookupUnavailable;
        }
        catch (JsonException)
        {
            return Errors.Shop.GstLookupUnavailable;
        }
    }

    private const int MaxRetryAfterSeconds = 300;

    private int RetryAfterSeconds(RetryConditionHeaderValue? retryAfter)
    {
        var delay = retryAfter?.Delta ?? (retryAfter?.Date - timeProvider.GetUtcNow());
        return (int)Math.Clamp(Math.Ceiling(delay?.TotalSeconds ?? 60), 1, MaxRetryAfterSeconds);
    }

    private static async Task<ErrorOr<ExternalShopGstLookup>> ReadRegistrationAsync(
        HttpResponseMessage response,
        string gstin,
        CancellationToken ct)
    {
        await using var content = await response.Content.ReadAsStreamAsync(ct);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: ct);
        var payload = document.RootElement;
        if (payload.ValueKind != JsonValueKind.Object
            || !payload.TryGetProperty("success", out var success) || success.ValueKind != JsonValueKind.True
            || !payload.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("provider", out var source) || source.ValueKind != JsonValueKind.String
            || data.TryGetProperty("isTestData", out var isTest) && isTest.ValueKind == JsonValueKind.True)
        {
            return Errors.Shop.GstLookupUnavailable;
        }

        var preview = data.Deserialize<ShopGstLookupPreview>(SerializerOptions);
        var provider = source.GetString();
        if (string.IsNullOrWhiteSpace(provider) || provider.Length > 32
            || preview is null || !string.Equals(preview.Gstin, gstin, StringComparison.OrdinalIgnoreCase))
        {
            return Errors.Shop.GstLookupUnavailable;
        }

        return new ExternalShopGstLookup.Found(preview with { Gstin = gstin }, provider, payload.GetRawText());
    }
}
