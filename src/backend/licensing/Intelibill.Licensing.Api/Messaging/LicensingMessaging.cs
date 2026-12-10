using System.Reflection;
using Intelibill.Licensing.Application;
using Intelibill.Shared.Web.Messaging;

namespace Intelibill.Licensing.Api.Messaging;

/// <summary>
/// Licensing's in-process Wolverine dispatch: controllers call <c>IMessageBus.InvokeAsync</c> and a handler in
/// Licensing.Application answers. Nothing is added to the shared setup but the handler assembly.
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
        });
}
