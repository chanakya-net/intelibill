using System.Text.Json;
using System.Text.Json.Serialization;
using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Common.Errors;

namespace Intelibill.Licensing.Api.AdminIdentities;

/// <summary>
/// The provider console's write gate (origin and CSRF proof) and its bounded strict JSON body read, shared by the
/// catalogue controllers and the provider routes that answer like them.
/// </summary>
internal static class ProviderConsoleWrites
{
    private const int MaxRequestBytes = 4096;

    // Numbers must be JSON numbers, every member must be known and appear once: a typo can never become a
    // silently missing (or defaulted) commercial fact.
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    internal static async Task<IResult?> AcceptAsync(HttpContext context, AdminSignInHttp http)
    {
        var origin = await http.ReadOriginAsync(context);
        return origin is null || !http.AcceptsMutation(context, origin) ? InvitationRequestGate.Refused(context) : null;
    }

    internal static async Task<(AdminSessionCaller? Caller, T? Value, IResult? Refusal)> ReadAsync<T>(HttpContext context,
        int maxRequestBytes = MaxRequestBytes)
        where T : class
    {
        if (ProviderSessions.ReadCaller(context.User) is not { } caller)
        {
            return (null, null, LicensingProblems.Problem(context, Errors.Admin.SessionEnded));
        }

        if (context.Request.ContentLength > maxRequestBytes)
        {
            return (caller, null, TooLarge(context));
        }

        var buffer = new byte[maxRequestBytes + 1];
        var length = 0;
        int read;
        while (length < buffer.Length
               && (read = await context.Request.Body.ReadAsync(buffer.AsMemory(length), context.RequestAborted)) > 0)
        {
            length += read;
        }

        if (length > maxRequestBytes)
        {
            return (caller, null, TooLarge(context));
        }

        if (!context.Request.HasJsonContentType())
        {
            return (caller, null, null);
        }

        try
        {
            return (caller, JsonSerializer.Deserialize<T>(buffer.AsSpan(0, length), Strict), null);
        }
        catch (JsonException)
        {
            return (caller, null, null);
        }
    }

    private static IResult TooLarge(HttpContext context) =>
        LicensingProblems.Problem(context, 413, Errors.Admin.RequestTooLarge);
}
