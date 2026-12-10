using System.Reflection;
using JasperFx;
using JasperFx.CodeGeneration;
using JasperFx.CodeGeneration.Model;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.FluentValidation;
using Wolverine.Runtime.Handlers;

namespace Intelibill.Shared.Web.Messaging;

public static class WolverineHostExtensions
{
    /// <summary>
    /// Registers Wolverine the way both API hosts run it: in-process dispatch only, handlers compiled at run time
    /// in Development and loaded from pre-generated code in Production, FluentValidation middleware for the
    /// validators a host registers itself, and no failure log or exception span event of Wolverine's own.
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
            // A failed handler's exception reaches ExceptionHandlingMiddleware, which logs it through the redactor.
            // Wolverine's own failure log would add the message's ToString() (a caller, a signed proof, a payload)
            // and the exception's text.
            opts.Policies.Add(new HandlerFailuresNotLogged());
            // Exception messages can carry request data; the span keeps the error status and exception type only.
            opts.Tracking.RecordExceptionsOnSpans = false;
            configureHost(opts);
            // Last, as when Wolverine resolved it at start-up: the host's own discovery keeps its place in the scan order.
            opts.ApplicationAssembly = applicationAssembly;
        });
        return services;
    }

    private sealed class HandlerFailuresNotLogged : IHandlerPolicy
    {
        public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
        {
            foreach (var chain in chains)
                chain.FailureLogLevel = LogLevel.None;
        }
    }
}
