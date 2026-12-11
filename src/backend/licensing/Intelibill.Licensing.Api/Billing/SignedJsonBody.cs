using System.Security.Cryptography;
using System.Text.Json;

namespace Intelibill.Licensing.Api.Billing;

/// <summary>A JSON body whose exact bytes a signed assertion names by their SHA-256 digest.</summary>
internal static class SignedJsonBody
{
    private static readonly JsonSerializerOptions StrictJson = new()
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    /// <summary>
    /// Read at most the contract's body size, require the signed digest of the exact bytes received, then
    /// deserialize strictly. Anything else is a request the assertion does not describe.
    /// </summary>
    internal static async Task<T?> ReadAsync<T>(HttpRequest request, string digest, int limit,
        CancellationToken cancellationToken) where T : class
    {
        if (request.ContentLength is not > 0 || request.ContentLength > limit ||
            request.Headers.ContainsKey("Transfer-Encoding") ||
            !string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var buffer = new byte[(int)request.ContentLength.Value];
        try
        {
            await request.Body.ReadExactlyAsync(buffer, cancellationToken);
            if (await request.Body.ReadAsync(new byte[1], cancellationToken) != 0 ||
                Convert.ToHexStringLower(SHA256.HashData(buffer)) != digest)
            {
                return null;
            }

            return JsonSerializer.Deserialize<T>(buffer, StrictJson);
        }
        catch (Exception exception) when (exception is JsonException or EndOfStreamException or BadHttpRequestException)
        {
            return null;
        }
    }
}
