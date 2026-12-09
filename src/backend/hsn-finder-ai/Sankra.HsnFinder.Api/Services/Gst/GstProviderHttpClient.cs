using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using HsnFinder.Api.Models.Responses;

namespace HsnFinder.Api.Services.Gst;

public sealed class GstProviderHttpClient(HttpClient httpClient, ILogger<GstProviderHttpClient> logger)
{
    internal async Task<GstLookupResult> LookupAsync(
        HttpRequestMessage request,
        string gstin,
        Func<JsonElement, string, GstRegistration?> readRegistration,
        CancellationToken cancellationToken)
    {
        try
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return MapFailure(response);
            }

            await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var payload = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
            var registration = readRegistration(payload.RootElement, gstin);

            return registration is null
                ? GstLookupErrors.InvalidResponse
                : new GstLookupResult(HttpStatusCode.OK, registration);
        }
        catch (JsonException)
        {
            logger.LogWarning("GST lookup provider returned malformed JSON.");
            return GstLookupErrors.InvalidResponse;
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("GST lookup provider request failed.");
            return GstLookupErrors.Unavailable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("GST lookup provider request timed out.");
            return GstLookupErrors.Unavailable;
        }
    }

    private GstLookupResult MapFailure(HttpResponseMessage response)
    {
        if ((int)response.StatusCode >= 500 || response.StatusCode is
            HttpStatusCode.Unauthorized or HttpStatusCode.PaymentRequired or HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            logger.LogWarning("GST lookup provider returned HTTP {StatusCode}.", (int)response.StatusCode);
        }

        return response.StatusCode switch
        {
            HttpStatusCode.Accepted => GstLookupErrors.Pending with
            {
                RetryAfter = response.Headers.RetryAfter ?? new RetryConditionHeaderValue(TimeSpan.FromMinutes(1))
            },
            HttpStatusCode.BadRequest => GstLookupErrors.InvalidIdentifier,
            HttpStatusCode.NotFound => GstLookupErrors.NotFound,
            HttpStatusCode.PaymentRequired => GstLookupErrors.InsufficientCredits,
            _ => GstLookupErrors.Unavailable with { RetryAfter = response.Headers.RetryAfter }
        };
    }
}
