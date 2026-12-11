using Intelibill.Licensing.Api.Observability;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;

namespace Intelibill.Licensing.Api.Unit.Tests;

public sealed class LicensingLoggingOptionsTests
{
    [Fact]
    public void DefaultsMaskPersonalDataAndBufferTenThousandEvents()
    {
        var options = new LicensingLoggingOptions();

        Assert.True(options.EnablePiiMasking);
        Assert.Equal(10_000, options.AsyncBufferSize);
        Assert.Equal("Information", options.MinimumLevel);
        Assert.Equal("Observability:Logging", LicensingLoggingOptions.SectionName);
    }

    [Fact]
    public void AddLicensingTelemetryRegistersATracerProvider()
    {
        var services = new ServiceCollection();

        services.AddLicensingTelemetry();

        using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetService<TracerProvider>());
    }
}
