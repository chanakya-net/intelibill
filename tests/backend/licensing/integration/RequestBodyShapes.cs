using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Routing;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// JSON bodies that only some serializer settings accept: a null or array root, an unknown property, and, when the
/// request type can be found, one known property spelled as declared, with its case changed, repeated, as a quoted
/// number and with the wrong JSON type. Licensing routes read their own body, so the request type is found by
/// reading the handler's IL for the generic body-reading call it makes. A converted route that binds the body
/// with other settings answers these differently.
/// </summary>
internal static class RequestBodyShapes
{
    internal static readonly (string Name, string Body)[] GenericCases =
    [
        ("json-null", "null"),
        ("json-array", "[]"),
        ("unknown-property", """{"unexpectedProperty":1}"""),
    ];

    private const int Call = 0x28;
    private const int CallVirtual = 0x6F;

    internal static IEnumerable<(string Name, string Body)> For(RouteEndpoint endpoint)
    {
        if (EndpointMethods.Get(endpoint) is not { } handler
            || RequestType(handler) is not { } type)
        {
            yield break;
        }

        var properties = Properties(type).ToArray();
        var first = properties[0];

        var sample = Sample(first.PropertyType);
        yield return ("known-property", $"{{\"{first.Name}\":{sample}}}");
        yield return ("case-changed-property", $"{{\"{ChangeCase(first.Name)}\":{sample}}}");
        yield return ("duplicate-property", $"{{\"{first.Name}\":{sample},\"{first.Name}\":{sample}}}");
        yield return ("wrong-type-property", $"{{\"{first.Name}\":{(sample == "[]" ? "\"fixture\"" : "[]")}}}");
        foreach (var number in properties.Where(item => IsNumber(item.PropertyType)).Take(1))
        {
            yield return ("quoted-number", $"{{\"{number.Name}\":\"1\"}}");
        }
    }

    private static Type? RequestType(MethodInfo handler) =>
        CalledGenericMethods(handler, depth: 2)
            .Where(method => method.Name.StartsWith("Read", StringComparison.Ordinal)
                || method.Name.StartsWith("Deserialize", StringComparison.Ordinal))
            .SelectMany(method => method.GetGenericArguments())
            .FirstOrDefault(type => type.Namespace?.StartsWith("Intelibill", StringComparison.Ordinal) == true
                && type.IsClass && Properties(type).Any());

    // A crude scan: every call or callvirt operand is resolved, and tokens that are not methods are skipped.
    private static IEnumerable<MethodInfo> CalledGenericMethods(MethodInfo method, int depth)
    {
        foreach (var body in Bodies(method))
        {
            var il = body.GetMethodBody()?.GetILAsByteArray() ?? [];
            for (var offset = 0; offset + 4 < il.Length; offset++)
            {
                if (il[offset] is not (Call or CallVirtual) || Resolve(body.Module, BitConverter.ToInt32(il, offset + 1))
                        is not MethodInfo called)
                {
                    continue;
                }

                if (called.IsGenericMethod)
                {
                    yield return called;
                }

                if (depth > 0 && called.DeclaringType?.Assembly == method.DeclaringType?.Assembly && !called.IsGenericMethod)
                {
                    foreach (var nested in CalledGenericMethods(called, depth - 1))
                    {
                        yield return nested;
                    }
                }
            }
        }
    }

    private static IEnumerable<MethodBase> Bodies(MethodInfo method)
    {
        yield return method;
        if (method.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType is { } machine
            && machine.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) is { } next)
        {
            yield return next;
        }
    }

    private static MethodBase? Resolve(Module module, int token)
    {
        var table = (token >> 24) & 0xFF;
        if (table is not (0x06 or 0x0A or 0x2B))
        {
            return null;
        }

        try
        {
            return module.ResolveMethod(token);
        }
        catch (Exception exception) when (exception is ArgumentException or BadImageFormatException)
        {
            return null;
        }
    }

    private static IEnumerable<(string Name, Type PropertyType)> Properties(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.CanWrite || type.GetConstructors().Any(constructor => constructor.GetParameters()
                .Any(parameter => string.Equals(parameter.Name, property.Name, StringComparison.OrdinalIgnoreCase))))
            .Where(property => property.GetCustomAttribute<JsonIgnoreAttribute>() is null)
            .OrderBy(property => property.MetadataToken)
            .Select(property => (property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name
                ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name), property.PropertyType));

    private static string ChangeCase(string name) =>
        char.IsUpper(name[0]) ? char.ToLowerInvariant(name[0]) + name[1..] : char.ToUpperInvariant(name[0]) + name[1..];

    private static bool IsNumber(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying == typeof(int) || underlying == typeof(long) || underlying == typeof(decimal)
            || underlying == typeof(uint) || underlying == typeof(short) || underlying == typeof(double);
    }

    private static string Sample(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying switch
        {
            _ when underlying == typeof(string) => "\"fixture\"",
            _ when underlying == typeof(Guid) => "\"00000000-0000-4000-8000-000000000001\"",
            _ when underlying == typeof(bool) => "true",
            _ when IsNumber(underlying) => "1",
            _ when underlying == typeof(DateTimeOffset) || underlying == typeof(DateTime) => "\"2026-11-14T12:00:00+00:00\"",
            _ when underlying == typeof(DateOnly) => "\"2026-11-14\"",
            _ when underlying.IsEnum => "\"" + Enum.GetNames(underlying)[0] + "\"",
            _ when typeof(IEnumerable).IsAssignableFrom(underlying) => "[]",
            _ => "{}",
        };
    }
}
