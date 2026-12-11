using System.Globalization;

namespace Intelibill.Licensing.Api.Mvc;

/// <summary>
/// Parses a route, query or header value with the same <c>TryParse</c> method, styles and invariant culture that a
/// Minimal API endpoint parameter uses (<c>ParameterBindingMethodCache</c> in ASP.NET Core). MVC's type converters
/// differ: they accept hexadecimal integers, ignore enum case and convert dates in the server's time zone.
/// </summary>
internal static class MinimalApiValueParser
{
    private const NumberStyles Integer = NumberStyles.Integer;
    private const NumberStyles Decimal = NumberStyles.Number;
    private const DateTimeStyles LocalDate = DateTimeStyles.AllowWhiteSpaces;
    private const DateTimeStyles UniversalDateTime = DateTimeStyles.AdjustToUniversal | DateTimeStyles.AllowWhiteSpaces;
    private const DateTimeStyles UniversalOffset = DateTimeStyles.AssumeUniversal | DateTimeStyles.AllowWhiteSpaces;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly Dictionary<Type, Func<string, object?>> Parsers = new()
    {
        [typeof(string)] = text => text,
        [typeof(Guid)] = text => Guid.TryParse(text, Invariant, out var value) ? value : null,
        [typeof(bool)] = text => bool.TryParse(text, out var value) ? value : null,
        [typeof(int)] = text => int.TryParse(text, Integer, Invariant, out var value) ? value : null,
        [typeof(long)] = text => long.TryParse(text, Integer, Invariant, out var value) ? value : null,
        [typeof(decimal)] = text => decimal.TryParse(text, Decimal, Invariant, out var value) ? value : null,
        [typeof(DateTime)] = text => DateTime.TryParse(text, Invariant, UniversalDateTime, out var value) ? value : null,
        [typeof(DateTimeOffset)] = text => DateTimeOffset.TryParse(text, Invariant, UniversalOffset, out var value) ? value : null,
        [typeof(DateOnly)] = text => DateOnly.TryParse(text, Invariant, LocalDate, out var value) ? value : null,
        [typeof(TimeSpan)] = text => TimeSpan.TryParse(text, Invariant, out var value) ? value : null,
    };

    /// <summary>Whether a parameter of this type (or its nullable form) can be bound here.</summary>
    internal static bool Supports(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        return underlying.IsEnum || Parsers.ContainsKey(underlying);
    }

    internal static bool TryParse(Type type, string text, out object? value)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying.IsEnum)
        {
            return Enum.TryParse(underlying, text, ignoreCase: false, out value);
        }

        value = Parsers[underlying](text);
        return value is not null;
    }
}
