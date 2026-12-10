using System.Reflection;
using Intelibill.Licensing.Application;
using Intelibill.Shared.Web.Messaging;
using JasperFx;
using JasperFx.CodeGeneration;
using Wolverine.Configuration;
using Wolverine.Runtime.Handlers;

namespace Intelibill.Licensing.Api.Messaging;

/// <summary>
/// Licensing's in-process Wolverine dispatch: controllers call <c>IMessageBus.InvokeAsync</c> and a handler in
/// Licensing.Application answers. Nothing else is added to the shared setup but what keeps a dispatched request
/// logged and traced as it was before dispatch.
/// </summary>
internal static class LicensingMessaging
{
    /// <summary>
    /// The assembly whose handlers controllers dispatch to. Wolverine discovers them by convention, as merchant does: a
    /// public class named <c>*Handler</c> with a <c>Handle</c> method. Inner workflows that handlers and workers inject
    /// directly are named <c>*Operation</c>, so discovery never takes them for handlers.
    /// </summary>
    internal static Assembly HandlerAssembly => typeof(DependencyInjection).Assembly;

    /// <summary>
    /// Production passes <c>typeof(Program).Assembly</c> and <see cref="HandlerAssembly"/>. The parameters exist only so
    /// the Api unit tests can run the same setup with their probe handlers; nothing else passes other values.
    /// </summary>
    internal static IServiceCollection AddLicensingMessaging(
        this IServiceCollection services,
        Assembly hostAssembly,
        Assembly handlerAssembly) =>
        services.AddInteliBillWolverine(hostAssembly, opts =>
        {
            opts.Discovery.IncludeAssembly(handlerAssembly);
            // A failed handler's exception reaches ExceptionHandlingMiddleware, which logs it through the redactor as
            // it did for a Minimal API endpoint. Wolverine's own failure log would add the message's ToString() (a
            // caller, a signed proof, a payload) and the exception's text.
            opts.Policies.Add(new HandlerFailuresNotLogged());
            // Exception messages can carry request data; the span keeps the error status and exception type only.
            opts.Tracking.RecordExceptionsOnSpans = false;
        });

    private sealed class HandlerFailuresNotLogged : IHandlerPolicy
    {
        public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
        {
            foreach (var chain in chains)
                chain.FailureLogLevel = LogLevel.None;
        }
    }
}
