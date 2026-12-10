using System.Security.Claims;
using System.Text.Encodings.Web;
using Intelibill.Licensing.Api.Mvc;
using Intelibill.Shared.Web;
using Intelibill.Shared.Web.Middleware;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Api.Unit.Tests;

/// <summary>
/// In-memory hosts with the licensing MVC setup, the shared safe error middleware and the probe controllers of this
/// test assembly, in the environment licensing test hosts use (<c>Testing</c>) unless a test asks for another.
/// </summary>
internal static class ProbeHosts
{
    internal const string ProbeScheme = "Probe";
    internal const string ProbeUserHeader = "X-Probe-User";

    internal static async Task<WebApplication> StartAsync(
        Action<IServiceCollection>? services = null,
        Action<WebApplication>? map = null,
        Action<WebApplicationBuilder>? builder = null,
        string environment = "Testing")
    {
        var host = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = environment,
            ApplicationName = typeof(ProbeHosts).Assembly.GetName().Name,
        });
        host.WebHost.UseTestServer();
        builder?.Invoke(host);
        host.Services.AddSafeErrorHandling();
        host.Services.AddLicensingControllers();
        host.Services.AddAuthentication(ProbeScheme).AddScheme<AuthenticationSchemeOptions, HeaderUser>(ProbeScheme, null);
        host.Services.AddAuthorization();
        services?.Invoke(host.Services);

        var app = host.Build();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        map?.Invoke(app);
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    /// <summary>Authenticates a request that carries <see cref="ProbeUserHeader"/>; any other request is anonymous.</summary>
    private sealed class HeaderUser(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.ContainsKey(ProbeUserHeader))
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "probe")], Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }
}
