using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Scalar.AspNetCore;

namespace Intelibill.Licensing.Api.OpenApi;

/// <summary>
/// The OpenAPI document and the Scalar reference, in Development only, as the merchant API serves them. Routes another
/// service calls with a signed request (everything under <c>/internal</c>, and the payment provider's webhook) are left
/// out: their callers sign requests, and the reference is for people. Every other operation says how it admits a caller.
/// </summary>
internal static class LicensingApiReference
{
    private static readonly string[] ServiceSignedPrefixes = ["internal/", "api/payments/webhooks/"];

    internal static IServiceCollection AddLicensingApiReference(this IServiceCollection services, IHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
        {
            return services;
        }

        // Licensing controllers carry no [ApiController] (the licensing binding-parity contract), which is what makes an action visible to
        // the API explorer. Development shows them; elsewhere the explorer is never asked.
        services.Configure<MvcOptions>(options => options.Conventions.Add(new VisibleToApiExplorer()));
        services.AddOpenApi(options =>
        {
            options.ShouldInclude = description =>
                (description.GroupName is null || description.GroupName == options.DocumentName)
                && !IsServiceSigned(description);
            options.AddOperationTransformer((operation, context, _) =>
            {
                operation.Description = Admission(context.Description.ActionDescriptor.EndpointMetadata);
                return Task.CompletedTask;
            });
        });
        return services;
    }

    internal static void MapLicensingApiReference(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment())
        {
            return;
        }

        app.MapOpenApi().AllowAnonymous();
        app.MapGroup(string.Empty).AllowAnonymous().MapScalarApiReference();
    }

    private static bool IsServiceSigned(ApiDescription description) =>
        ServiceSignedPrefixes.Any(prefix =>
            description.RelativePath?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true);

    /// <summary>The policies and schemes a caller must satisfy, if any.</summary>
    private static string Admission(IList<object> metadata)
    {
        var authorization = metadata.OfType<IAuthorizeData>().ToArray();
        if (authorization.Length == 0 || metadata.OfType<IAllowAnonymous>().Any())
        {
            return "Admits a caller without a session; the action enforces its own request gates.";
        }

        var policies = authorization.Select(data => data.Policy).OfType<string>().Distinct(StringComparer.Ordinal);
        var schemes = authorization.Select(data => data.AuthenticationSchemes).OfType<string>().Distinct(StringComparer.Ordinal);
        var policy = string.Join(", ", policies.DefaultIfEmpty("the default provider business policy"));
        return schemes.Any()
            ? $"Requires authorization: {policy}, through {string.Join(", ", schemes)}."
            : $"Requires authorization: {policy}.";
    }

    private sealed class VisibleToApiExplorer : IApplicationModelConvention
    {
        public void Apply(ApplicationModel application)
        {
            foreach (var controller in application.Controllers)
            {
                controller.ApiExplorer.IsVisible ??= true;
            }
        }
    }
}
