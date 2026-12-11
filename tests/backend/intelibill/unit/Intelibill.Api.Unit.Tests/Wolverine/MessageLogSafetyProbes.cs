using System.Globalization;
using ErrorOr;
using Intelibill.Api.Extensions;
using Intelibill.Infrastructure.Extensions;
using Intelibill.Shared.Web;
using Intelibill.Shared.Web.Messaging;
using Intelibill.Shared.Web.Middleware;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace Intelibill.Api.Unit.Tests.Wolverine;

/// <summary>A failing handler's message carries <see cref="MessageLogSafetyProbes.Sentinel"/> as a signed proof.</summary>
public sealed record FailingLogProbe(string SignedProof);

/// <summary>A successful message that carries <see cref="MessageLogSafetyProbes.Sentinel"/> as a signed proof.</summary>
public sealed record EchoLogProbe(string SignedProof);

public sealed class FailingLogProbeHandler
{
#pragma warning disable CA1062 // An explicit null guard on probe would change exception behavior.
    public static ErrorOr<string> Handle(FailingLogProbe probe) =>
        throw new InvalidOperationException($"The store refused proof {probe.SignedProof}.");
#pragma warning restore CA1062
}

public sealed class EchoLogProbeHandler
{
#pragma warning disable CA1062 // An explicit null guard on probe would change exception behavior.
    public static ErrorOr<string> Handle(EchoLogProbe probe) => probe.SignedProof.Length.ToString(CultureInfo.InvariantCulture);
#pragma warning restore CA1062
}

/// <summary>
/// An in-memory host with the merchant API's logging, tracing, safe error middleware and shared Wolverine setup, and
/// two routes that dispatch the probe messages the way a merchant controller dispatches a command.
/// </summary>
internal static class MessageLogSafetyProbes
{
    internal const string Sentinel = "SENTINEL-signed-proof-5b81d0c4";

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    internal static async Task<WebApplication> StartAsync(Action<IServiceCollection> services)
#pragma warning restore CA1506
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
            ApplicationName = typeof(MessageLogSafetyProbes).Assembly.GetName().Name,
        });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Observability:Logging:MinimumLevel"] = "Information",
            // Nothing listens here: the exporters must not reach a real collector from a unit test.
            ["Observability:NewRelic:OtlpEndpoint"] = "http://127.0.0.1:9",
            ["Observability:NewRelic:ApiKey"] = "unit-test",
            ["Observability:NewRelic:ServiceVersion"] = "unit-test",
            ["Observability:NewRelic:Environment"] = "unit-test",
        });
        builder.Services.AddObservabilityOptions(builder.Configuration);
        builder.AddInteliBillSerilog();
        builder.Services.AddInteliBillOpenTelemetry(builder.Configuration);
        builder.Services.AddSafeErrorHandling();
        builder.Services.AddInteliBillWolverine(typeof(MessageLogSafetyProbes).Assembly, opts =>
        {
            opts.Discovery.DisableConventionalDiscovery();
            opts.Discovery.IncludeType<FailingLogProbeHandler>();
            opts.Discovery.IncludeType<EchoLogProbeHandler>();
        });
        builder.Services.CritterStackDefaults(options =>
        {
            options.Production.GeneratedCodeMode = TypeLoadMode.Dynamic;
            options.Production.AssertAllPreGeneratedTypesExist = false;
        });
        services(builder.Services);

        var app = builder.Build();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        app.MapPost("/probe/fail", async (IMessageBus bus, HttpContext context) =>
            Answer(await bus.InvokeAsync<ErrorOr<string>>(new FailingLogProbe(Sentinel), context.RequestAborted)));
        app.MapPost("/probe/echo", async (IMessageBus bus, HttpContext context) =>
            Answer(await bus.InvokeAsync<ErrorOr<string>>(new EchoLogProbe(Sentinel), context.RequestAborted)));
        await app.StartAsync();
        return app;
    }

    private static IResult Answer(ErrorOr<string> result) =>
        result.IsError ? Results.Problem(statusCode: 409) : Results.Json(result.Value);
}
