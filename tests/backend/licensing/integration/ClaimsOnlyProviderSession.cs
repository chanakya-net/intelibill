using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Test-only stand-in for the provider session scheme. It passes the business-session policy without reading
/// the database, so a test can reach the route body with claims a real session never lacks (no session claims)
/// or with a session the store does not know, and observe how the route itself answers. A principal without the
/// business-session claim is authenticated but fails every provider policy.
/// </summary>
internal sealed class ClaimsOnlyProviderSession(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    internal const string Header = "X-Fixture-Session";
    internal const string WithoutSessionClaims = "no-session-claims";
    internal const string UnknownSession = "unknown-session";
    internal const string WithoutBusinessClaim = "no-business-claim";
    internal static readonly Guid AdminId = new("0c0c0c0c-0000-4000-8000-000000000001");
    internal static readonly Guid SessionId = new("0d0d0d0d-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset Instant = new(2031, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static void Use(IServiceCollection services) =>
        services.PostConfigure<AuthenticationOptions>(authentication =>
        {
            foreach (var scheme in authentication.Schemes.Where(scheme => scheme.Name == "ProviderSession"))
            {
                scheme.HandlerType = typeof(ClaimsOnlyProviderSession);
            }
        });

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var kind = Request.Headers[Header].ToString();
        if (kind is WithoutBusinessClaim)
        {
            return Task.FromResult(Authenticated([new Claim(ClaimTypes.NameIdentifier, AdminId.ToString())]));
        }

        if (kind is not (WithoutSessionClaims or UnknownSession))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, AdminId.ToString()),
            new("provider_mfa_at", Instant.ToString("O", CultureInfo.InvariantCulture)),
            new("provider_business_session", "true"),
            new("provider_capability", "support"),
        };
        if (kind == UnknownSession)
        {
            claims.Add(new Claim("provider_session_id", SessionId.ToString()));
            claims.Add(new Claim("provider_access_expires", Instant.AddYears(1).ToString("O", CultureInfo.InvariantCulture)));
        }

        return Task.FromResult(Authenticated(claims));
    }

    private AuthenticateResult Authenticated(IEnumerable<Claim> claims) => AuthenticateResult.Success(
        new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name));
}
