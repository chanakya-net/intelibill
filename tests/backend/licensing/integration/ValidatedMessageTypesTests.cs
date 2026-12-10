using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Wolverine's FluentValidation middleware runs a message's registered <see cref="IValidator{T}"/> before its handler,
/// and so before any check in the handler. No dispatched message has one yet: licensing validates inside its handlers,
/// after authority, as it did behind Minimal API. A message added to this list must keep that order (an
/// unauthorized caller with an invalid body still gets the refusal it got before).
/// </summary>
public sealed class ValidatedMessageTypesTests
{
    [Fact]
    public async Task No_dispatched_message_has_a_registered_validator()
    {
        Type[] validated = [];
        await using var api = DispatchHosts.Licensing(configure: services => validated = services
            .Where(service => service.ServiceType.IsGenericType
                && service.ServiceType.GetGenericTypeDefinition() == typeof(IValidator<>))
            .Select(service => service.ServiceType.GetGenericArguments()[0])
            .ToArray());

        var dispatched = DispatchHosts.Chains(api.Services).Select(chain => chain.MessageType).ToHashSet();

        Assert.NotEmpty(validated);
        Assert.Empty(validated.Where(dispatched.Contains).Select(type => type.FullName));
    }
}
