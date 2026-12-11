using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// The merchant host owns shop suspension at the request, the per-tenant rate limits and audit storage. Licensing
/// keeps its own access suspension, sign-in budgets and audit events, and registers none of the merchant's services.
/// </summary>
public sealed class LicensingHostRegistrationTests
{
    private static readonly string[] MerchantAssemblies =
    [
        "Intelibill.Api",
        "Intelibill.Application",
        "Intelibill.Domain",
        "Intelibill.Infrastructure",
    ];

    private static readonly Type[] MerchantConcerns =
    [
        typeof(ISuspensionAccessReader),
        typeof(IRateLimitPolicyResolver),
        typeof(IAtomicRateLimitStore),
        typeof(IAuditOutboxWriter),
        typeof(IAuditBlobReader),
        typeof(IAuditTableQueryService),
    ];

    [Fact]
    public async Task The_licensing_host_registers_no_merchant_suspension_rate_limit_or_audit_storage()
    {
        IServiceCollection? registered = null;
        await using var api = DispatchHosts.Licensing(services => registered = services);

        var isService = api.Services.GetRequiredService<IServiceProviderIsService>();
        Assert.NotNull(registered);
        var merchant = registered
            .SelectMany(descriptor => new[] { descriptor.ServiceType, Implementation(descriptor) }
                .Concat(RegistrationFactoryTypes.For(descriptor)))
            .OfType<Type>()
            .Where(type => MerchantAssemblies.Contains(type.Assembly.GetName().Name, StringComparer.Ordinal))
            .Select(type => type.FullName);

        Assert.Empty(merchant);
        Assert.All(MerchantConcerns, concern => Assert.False(isService.IsService(concern), concern.FullName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_factory_declared_outside_the_merchant_still_exposes_its_merchant_implementation(bool keyed)
    {
        var services = new ServiceCollection();
        if (keyed)
        {
            services.AddKeyedSingleton<object>("probe", (_, _) => new RateLimitPolicyResolver(null!));
        }
        else
        {
            services.AddSingleton<object>(_ => new RateLimitPolicyResolver(null!));
        }

        var types = RegistrationFactoryTypes.For(Assert.Single(services));

        Assert.Contains(typeof(RateLimitPolicyResolver), types);
    }

    [Fact]
    public void A_factory_exposes_a_captured_merchant_even_when_the_capture_is_typed_as_object()
    {
        object merchant = new RateLimitPolicyResolver(null!);
        var services = new ServiceCollection();
        services.AddSingleton<object>(_ => merchant);

        var types = RegistrationFactoryTypes.For(Assert.Single(services));

        Assert.Contains(typeof(RateLimitPolicyResolver), types);
    }

    private static Type? Implementation(ServiceDescriptor descriptor) => descriptor.IsKeyedService
        ? descriptor.KeyedImplementationType ?? descriptor.KeyedImplementationInstance?.GetType()
        : descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType();
}
