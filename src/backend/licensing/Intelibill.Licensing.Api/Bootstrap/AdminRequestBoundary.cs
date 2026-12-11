using Intelibill.Licensing.Api.Http;
using Intelibill.Licensing.Application.Bootstrap;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Web.Logging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Licensing.Api.Bootstrap;

internal sealed class AdminRequestBoundary(RequestDelegate next, IConfiguration configuration)
{
    private readonly (HostString Private, HostString Public)? ingress = ReadIngress(configuration);

    public async Task InvokeAsync(HttpContext context, ISafeDiagnosticWriter diagnostic)
    {
        if (!context.Request.Path.StartsWithSegments("/api/admin", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        var endpoint = context.GetEndpoint();
        if (!ApplyConsoleAuthority(context.Request)
            || (endpoint is not null && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
                && endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count == 0))
        {
            await LicensingProblems.Problem(context, Errors.Admin.AccessDenied).ExecuteAsync(context);
            return;
        }

        try
        {
            await next(context);
        }
        catch (Exception exception) when (!context.Response.HasStarted && IsDatabaseUnavailable(exception))
        {
            var unavailable = Errors.Bootstrap.StorageUnavailable;
            diagnostic.Unexpected(exception, SafeDiagnosticContext.For(context, context.TraceIdentifier, unavailable.Code, 503));
            await LicensingProblems.Problem(context, unavailable).ExecuteAsync(context);
        }
    }

    private bool ApplyConsoleAuthority(HttpRequest request)
    {
        if (ingress is not { } origins)
        {
            return true;
        }

        if (!request.Host.Equals(origins.Private))
        {
            return false;
        }

        // Azure routes this hop on the private Host. Restore the configured browser authority for provider checks.
        request.Host = origins.Public;
        request.Scheme = Uri.UriSchemeHttps;
        return true;
    }

    private static (HostString Private, HostString Public)? ReadIngress(IConfiguration configuration)
    {
        var privateOrigin = configuration["AdminConsole:PrivateOrigin"];
        var publicOrigin = configuration["AdminConsole:PublicOrigin"];
        if (privateOrigin is null && publicOrigin is null)
        {
            return null;
        }

        if (!BootstrapValidation.IsOriginAllowed(privateOrigin, allowLoopbackHttp: false)
            || !BootstrapValidation.IsOriginAllowed(publicOrigin, allowLoopbackHttp: false))
        {
            throw new InvalidOperationException("AdminConsole requires both private and public HTTPS origins.");
        }

        var privateHost = new HostString(new Uri(privateOrigin!).Authority);
        var publicHost = new HostString(new Uri(publicOrigin!).Authority);
        if (privateHost.Equals(publicHost))
        {
            throw new InvalidOperationException("AdminConsole requires distinct private and public hosts.");
        }
        return (privateHost, publicHost);
    }

    // Under EF 10, the execution strategy wrapped transient write failures and the shared handler returned 500.
    private static bool IsDatabaseUnavailable(Exception exception) =>
        exception is NpgsqlException or TimeoutException
        || exception is DbUpdateException { InnerException: NpgsqlException { IsTransient: false } };
}
