using System.Net;
using System.Net.Http.Headers;
using HsnFinder.Api.Models.Responses;

namespace HsnFinder.Api.Services.Gst;

public sealed record GstLookupResult(
    HttpStatusCode Status,
    GstRegistration? Registration = null,
    string? Error = null,
    RetryConditionHeaderValue? RetryAfter = null);

internal static class GstLookupErrors
{
    public const string InvalidGstin = "Enter a valid 15-character GSTIN.";
    public const string InvalidRefresh = "Refresh must be true or false.";

    public static readonly GstLookupResult InvalidIdentifier = new(HttpStatusCode.BadRequest, Error: InvalidGstin);
    public static readonly GstLookupResult NotFound = new(HttpStatusCode.NotFound, Error: "GST registration was not found.");
    public static readonly GstLookupResult Unconfigured =
        new(HttpStatusCode.ServiceUnavailable, Error: "GST lookup provider is not configured.");

    public static readonly GstLookupResult Unavailable =
        new(HttpStatusCode.ServiceUnavailable, Error: "GST lookup provider is currently unavailable.");

    public static readonly GstLookupResult InsufficientCredits =
        new(HttpStatusCode.ServiceUnavailable, Error: "GST lookup provider has insufficient credits.");

    public static readonly GstLookupResult InvalidResponse =
        new(HttpStatusCode.BadGateway, Error: "GST lookup provider returned an invalid registration.");

    public static readonly GstLookupResult Pending =
        new(HttpStatusCode.Accepted, Error: "The GST registration lookup is pending.");
}
