using System.Reflection;
using System.Runtime.CompilerServices;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Builds a request body or decoded event without running its constructor, then writes the canary into every string
/// field, so a message that printed the body would print the canary too.
/// </summary>
internal static class CanaryBodies
{
    public static T Create<T>(string canary) where T : class
    {
        var body = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        var fields = typeof(T).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(field => field.FieldType == typeof(string));
        foreach (var field in fields)
            field.SetValue(body, canary);
        return body;
    }
}
