using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Intelibill.Shared.Contracts.V1;
using Microsoft.IdentityModel.Tokens;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Sends a recorded request as one of the callers the licensing host knows: nobody, a signed-in provider
/// administrator (session cookies, exact origin and CSRF proof), or the merchant API with a billing delegation
/// signed over the exact method, path and body. Session cookies are replayed as captured, never updated by an
/// answer.
/// </summary>
internal sealed partial class WireContractCallers(
    HttpClient client,
    IReadOnlyDictionary<string, WireContractCallers.ProviderSession> sessions,
    RSA delegationKey,
    TimeProvider clock)
{
    internal sealed record ProviderSession(IReadOnlyDictionary<string, string> Cookies, string Csrf);

    private static readonly Guid DelegatedActor = new("0b0b0b0b-0000-4000-8000-000000000001");
    private static readonly Guid DelegatedAccount = new("0a0a0a0a-0000-4000-8000-000000000001");

    internal async Task<HttpResponseMessage> SendAsync(JsonObject recorded, string caller)
    {
        var method = new HttpMethod(recorded["method"]!.GetValue<string>());
        var path = recorded["path"]!.GetValue<string>();
        var contentType = recorded["contentType"]?.GetValue<string>();
        var body = recorded["body"]?.GetValue<string>();
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        var bytes = body is null ? null : Encoding.UTF8.GetBytes(body);
        if (bytes is not null)
        {
            request.Content = new ByteArrayContent(bytes);
            if (contentType is not null)
            {
                request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
            }
        }

        if (recorded["accept"]?.GetValue<string>() is { } accept)
        {
            request.Headers.Accept.ParseAdd(accept);
        }

        if (method != HttpMethod.Get)
        {
            request.Headers.Add("Origin", SessionRefreshCookieBrowser.Origin);
        }

        if (sessions.TryGetValue(caller, out var session))
        {
            AddSession(request, session);
        }
        else if (caller == RouteBadInputCases.MerchantDelegation)
        {
            AddDelegation(request, method.Method, path, bytes ?? [], recorded["action"]?.GetValue<string>());
        }

        return await client.SendAsync(request);
    }

    private static void AddSession(HttpRequestMessage request, ProviderSession session)
    {
        request.Headers.Add("Cookie", string.Join("; ", session.Cookies.Select(pair => pair.Key + "=" + pair.Value)));
        if (request.Method != HttpMethod.Get)
        {
            request.Headers.Add("X-Admin-CSRF", session.Csrf);
        }
    }

    private void AddDelegation(HttpRequestMessage request, string method, string pathAndQuery, byte[] body, string? action)
    {
        action ??= BillingDelegationFixture.Action;
        var requestId = Guid.NewGuid();
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var header = new JsonObject
        {
            ["typ"] = "intelibill-merchant-billing-delegation+jwt",
            ["alg"] = "RS256",
            ["kid"] = BillingDelegationFixture.KeyId,
        };
        var claims = new JsonObject
        {
            ["v"] = 1,
            ["sub"] = DelegatedActor,
            ["iss"] = "InteliBill.Merchant.Billing",
            ["aud"] = "InteliBill.Licensing.Customer",
            ["verified_identity"] = true,
            ["account_id"] = AccountIn(pathAndQuery),
            ["action"] = action,
            ["request_id"] = requestId,
            ["jti"] = Guid.NewGuid(),
            ["iat"] = now,
            ["nbf"] = now,
            ["exp"] = now + 60,
            ["method"] = method,
            ["path"] = pathAndQuery,
            ["body_sha256"] = Convert.ToHexStringLower(SHA256.HashData(body)),
        };
        // Creation and listing actions are actor-scoped and never name an account.
        if (MerchantBillingDelegationV1.IsActorScoped(action))
        {
            claims.Remove("account_id");
        }

        var input = Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(header)) + "."
            + Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(claims.ToJsonString()));
        var signature = delegationKey.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            input + "." + Base64UrlEncoder.Encode(signature));
        request.Headers.Add(BillingDelegationFixture.RequestHeader, requestId.ToString("D"));
    }

    private static Guid AccountIn(string path)
    {
        var match = AccountPattern().Match(path);
        return match.Success && Guid.TryParse(match.Groups[1].Value, out var account) ? account : DelegatedAccount;
    }

    [GeneratedRegex("/accounts/([0-9a-fA-F-]{36})")]
    private static partial Regex AccountPattern();
}
