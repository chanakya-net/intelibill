using System.Reflection;
using JasperFx;
using JasperFx.CodeGeneration.Model;
using Wolverine;
using Wolverine.FluentValidation;

namespace Intelibill.Shared.Web.Messaging;

public static class WolverineHostExtensions
{
    /// <summary>
    /// Registers Wolverine the way both API hosts run it: in-process dispatch only, handlers compiled at run time
    /// in Development and loaded from pre-generated code in Production, and FluentValidation middleware for the
    /// validators a host registers itself.
    /// </summary>
    /// <param name="services">The host's service collection.</param>
    /// <param name="applicationAssembly">
    /// The API assembly that <c>codegen write</c> compiles the generated handler code into, and from which
    /// Production loads it.
    /// </param>
    /// <param name="configureHost">What only this host adds: handler discovery and host middleware.</param>
    public static IServiceCollection AddInteliBillWolverine(
        this IServiceCollection services,
        Assembly applicationAssembly,
        Action<WolverineOptions> configureHost)
    {
        ArgumentNullException.ThrowIfNull(applicationAssembly);
        ArgumentNullException.ThrowIfNull(configureHost);

        // Named, not inferred. Wolverine and JasperFx otherwise take the application assembly from the
        // caller's stack frame, which is now this library, and keep the first answer for the whole process,
        // so in a test run that hosts both APIs the second host would look for its generated handlers in the
        // first host's assembly.
        services.CritterStackDefaults(options => options.ApplicationAssembly = applicationAssembly);
        services.AddProductionWolverineCodeGeneration();

        // ExtensionDiscovery.ManualOnly: automatic discovery probes every file in the
        // output directory for [WolverineModule], including the Windows native binaries
        // that QuestPDF and SkiaSharp ship (runtimes/win-*/native/*.dll), and logs a
        // banner for each one it cannot load. Nothing here relies on a discovered
        // extension — FluentValidation is registered explicitly below and the merchant
        // host registers HTTP in AddWolverineHttp — so the scan produced noise and
        // startup delay and no behaviour.
        services.AddWolverine(ExtensionDiscovery.ManualOnly, opts =>
        {
            // Keep resolving internal validators and repositories from the request scope.
            opts.ServiceLocationPolicy = ServiceLocationPolicy.AllowedButWarn;
            opts.UseRuntimeCompilation();
            opts.UseFluentValidation(RegistrationBehavior.ExplicitRegistration);
            configureHost(opts);
            // Last, as when Wolverine resolved it at start-up: the host's own discovery keeps its place in the scan order.
            opts.ApplicationAssembly = applicationAssembly;
        });
        return services;
    }
}
