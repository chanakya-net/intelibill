using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine.Runtime;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Licensing turns Wolverine's conventional discovery off: a class becomes a message handler only by being listed in
/// the licensing messaging setup, never because its name ends in <c>Handler</c> (Licensing.Application has many).
/// </summary>
public sealed class WolverineHandlerGraphTests
{
    /// <summary>Every handler licensing controllers dispatch to, by full name.</summary>
    private static readonly string[] Expected = ["Intelibill.Licensing.Application.Status.ReadAccountStatusQueryHandler"];

    [Fact]
    public async Task The_registered_handlers_are_exactly_the_listed_ones()
    {
        await using var api = DispatchHosts.Licensing();

        var handlers = DispatchHosts.Chains(api.Services)
            .SelectMany(chain => chain.Handlers)
            .Select(handler => handler.HandlerType.FullName!)
            .Distinct()
            .Order(StringComparer.Ordinal);

        Assert.Equal(Expected, handlers);
    }

    /// <summary>
    /// Wolverine builds a handler from its constructor and ignores service keys: it resolved an unkeyed
    /// <see cref="TimeProvider"/> to a keyed billing clock. A handler takes such a service through a registered wrapper.
    /// </summary>
    [Fact]
    public async Task No_handler_takes_a_service_that_has_keyed_registrations()
    {
        HashSet<Type> keyed = [];
        await using var api = DispatchHosts.Licensing(services => keyed = services
            .Where(service => service.IsKeyedService)
            .Select(service => service.ServiceType)
            .ToHashSet());

        var parameters = DispatchHosts.Chains(api.Services)
            .SelectMany(chain => chain.Handlers)
            .SelectMany(handler => handler.HandlerType.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Concat(handler.Method.GetParameters()));

        Assert.Empty(parameters
            .Where(parameter => keyed.Contains(parameter.ParameterType))
            .Select(parameter => $"{parameter.Member.DeclaringType!.Name}({parameter.Name})"));
    }

    [Fact]
    public async Task Dispatch_writes_no_failure_log_and_no_exception_event_of_its_own()
    {
        await using var api = DispatchHosts.Licensing();

        var options = api.Services.GetRequiredService<IWolverineRuntime>().Options;

        Assert.False(options.Tracking.RecordExceptionsOnSpans);
        Assert.All(DispatchHosts.Chains(api.Services), chain => Assert.Equal(LogLevel.None, chain.FailureLogLevel));
    }
}
