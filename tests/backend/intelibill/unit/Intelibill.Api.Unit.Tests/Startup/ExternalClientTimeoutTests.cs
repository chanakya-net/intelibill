using Intelibill.Infrastructure;
using Intelibill.Infrastructure.Services.Auth;
using Intelibill.Infrastructure.Services.ProductLookup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Startup;

public sealed class ExternalClientTimeoutTests
{
    [Theory]
    [InlineData(ExternalProductLookupService.HttpClientName, 5)]
    [InlineData("HsnService", 40)]
    [InlineData(TwilioSmsSender.HttpClientName, 10)]
    public void NamedClient_BoundsEachOutboundAttempt(string name, int seconds)
    {
        using var provider = CreateSut();
        using var client = provider.GetRequiredService<IHttpClientFactory>().CreateClient(name);

        Assert.Equal(TimeSpan.FromSeconds(seconds), client.Timeout);
    }

    private static ServiceProvider CreateSut()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        services.AddInfrastructure(new ConfigurationBuilder().Build());
        return services.BuildServiceProvider();
    }
}
