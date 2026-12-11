using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Intelibill.Licensing.Api.Unit.Tests.Messaging;

/// <summary>
/// Builds decoded bodies without running constructors, filling nested strings, collection elements and dictionary
/// entries with the canary too. Cycles stop at the current object's ancestors rather than recursing forever.
/// </summary>
internal static class CanaryBodies
{
    public static T Create<T>(string canary) where T : class => (T)Create(typeof(T), canary, [])!;

    private static object? Create(Type type, string canary, HashSet<Type> ancestors)
    {
        if (type == typeof(string))
        {
            return canary;
        }

        if (type == typeof(byte[]))
        {
            return Encoding.UTF8.GetBytes(canary);
        }

        if (type.IsValueType)
        {
            return Activator.CreateInstance(type);
        }

        if (!ancestors.Add(type))
        {
            return null;
        }

        try
        {
            if (type.IsArray)
            {
                return ArrayOf(type.GetElementType()!, canary, ancestors);
            }

            if (type.IsGenericType && Collection(type, canary, ancestors) is { } collection)
            {
                return collection;
            }

            if (type.IsAbstract || type.IsInterface)
            {
                throw new InvalidOperationException($"No canary body factory for {type}.");
            }

            var body = RuntimeHelpers.GetUninitializedObject(type);
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                field.SetValue(body, Create(field.FieldType, canary, ancestors));
            }

            return body;
        }
        finally
        {
            ancestors.Remove(type);
        }
    }

    private static Array ArrayOf(Type element, string canary, HashSet<Type> ancestors)
    {
        var array = Array.CreateInstance(element, 1);
        array.SetValue(Create(element, canary, ancestors), 0);
        return array;
    }

    private static object? Collection(Type type, string canary, HashSet<Type> ancestors)
    {
        var arguments = type.GetGenericArguments();
        if (arguments.Length == 1)
        {
            var listType = typeof(List<>).MakeGenericType(arguments);
            if (!type.IsAssignableFrom(listType))
            {
                return null;
            }

            var list = (IList)Activator.CreateInstance(listType)!;
            list.Add(Create(arguments[0], canary, ancestors));
            return list;
        }

        if (arguments.Length != 2)
        {
            return null;
        }

        var dictionaryType = typeof(Dictionary<,>).MakeGenericType(arguments);
        if (!type.IsAssignableFrom(dictionaryType))
        {
            return null;
        }

        var dictionary = (IDictionary)Activator.CreateInstance(dictionaryType)!;
        dictionary.Add(Create(arguments[0], canary, ancestors)!, Create(arguments[1], canary, ancestors));
        return dictionary;
    }
}
