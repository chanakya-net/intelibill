using System.Reflection;
using Intelibill.Application.Common.Audit;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Infrastructure.Services.Audit;

/// <summary>
/// Registers audit capture core services, runtime redactor classifier, actor scope, and all
/// <see cref="IAuditManifestProvider"/> / <see cref="IAuditDomainEventMapProvider"/> modules
/// discovered in the Application and Infrastructure assemblies.
/// </summary>
internal static class AuditCaptureRegistration
{
    public static IServiceCollection AddAuditCapture(this IServiceCollection services)
    {
        services.AddSingleton<IAuditFieldClassifier, LogEventRedactorFieldClassifier>();
        services.AddScoped<AuditActorScope>();
        services.AddScoped<IAuditActorScope>(sp => sp.GetRequiredService<AuditActorScope>());

        Assembly[] assemblies =
        [
            typeof(AuditManifest).Assembly,
            typeof(AuditCaptureRegistration).Assembly,
        ];

        RegisterImplementations<IAuditManifestProvider>(services, assemblies);
        RegisterImplementations<IAuditDomainEventMapProvider>(services, assemblies);

        services.AddSingleton<AuditManifest>();
        services.AddSingleton<AuditActionMap>();

        return services;
    }

    private static void RegisterImplementations<TService>(
        IServiceCollection services,
        IEnumerable<Assembly> assemblies)
        where TService : class
    {
        var serviceType = typeof(TService);
        var implementations = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type =>
                type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false }
                && serviceType.IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal);

        foreach (var implementation in implementations)
        {
            services.AddSingleton(serviceType, implementation);
        }
    }
}
