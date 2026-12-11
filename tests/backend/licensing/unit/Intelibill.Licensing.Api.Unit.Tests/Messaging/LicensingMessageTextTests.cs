using System.Reflection;
using System.Runtime.CompilerServices;
using Intelibill.Licensing.Api.Messaging;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// A message carries callers, proofs and payloads, and a record prints every member. Every message a licensing
/// handler takes prints only its type name, whatever it holds, so no log or span that names it can leak a member.
/// </summary>
public sealed class LicensingMessageTextTests
{
    [Fact]
    public void Every_handled_message_prints_only_its_type_name()
    {
        var messages = LicensingMessaging.HandlerAssembly.GetExportedTypes()
            .Where(type => type.Name.EndsWith("Handler", StringComparison.Ordinal))
            .SelectMany(handler => handler.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            .Where(method => method.Name is "Handle" or "HandleAsync")
            .Select(method => method.GetParameters()[0].ParameterType)
            .ToArray();

        Assert.NotEmpty(messages);
        Assert.All(messages, message => Assert.Equal(message.Name, RuntimeHelpers.GetUninitializedObject(message).ToString()));
    }
}
