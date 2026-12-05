using Intelibill.Application;
using Intelibill.Infrastructure;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Delivery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Api.Unit.Tests.Startup;

public sealed class TimeProviderRegistrationTests
{
    [Fact]
    public void TimeProvider_DefaultRegistration_IsTheLastDescriptor()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddApplication();
        services.AddInfrastructure(configuration);

        var lastDescriptor = services.Last(descriptor => descriptor.ServiceType == typeof(TimeProvider));

        Assert.False(lastDescriptor.IsKeyedService);
        Assert.Same(TimeProvider.System, lastDescriptor.ImplementationInstance);

        using var provider = services.BuildServiceProvider();
        Assert.Same(TimeProvider.System, provider.GetRequiredService<TimeProvider>());
        Assert.Same(
            TimeProvider.System,
            provider.GetRequiredKeyedService<TimeProvider>(LeasedHttpDeliveryPump.LeaseClockKey));
        Assert.Same(
            TimeProvider.System,
            provider.GetRequiredKeyedService<TimeProvider>(ShopTrialsV1.DeliverySection));
    }
}
