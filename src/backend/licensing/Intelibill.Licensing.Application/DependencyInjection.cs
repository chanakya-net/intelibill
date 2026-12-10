using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Application.Bootstrap;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Licensing.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddLicensingApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped(provider => new ApplicationClock(provider.GetRequiredService<TimeProvider>()));
        // Registered by a factory so a dispatched handler locates it from the message's scope (one correlation id per
        // scope, shared with the stores) instead of Wolverine constructing a second instance itself.
        services.AddScoped(_ => new AuditEvidenceFactory());
        services.AddScoped(provider => new AdminCredentialSecrets(provider.GetRequiredService<IBootstrapSecrets>()));
        services.AddScoped<PrepareBootstrapAdminHandler>();
        services.AddScoped<BootstrapAdminHandler>();
        services.AddScoped<BootstrapContextReader>();
        services.AddScoped<InviteAdminHandler>();
        services.AddScoped<AcceptAdminInvitationHandler>();
        return services;
    }
}
