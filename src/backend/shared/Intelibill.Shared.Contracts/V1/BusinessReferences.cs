using System.Buffers;
using System.Security.Cryptography;

namespace Intelibill.Shared.Contracts.V1;

public static class BusinessReferences
{
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly SearchValues<char> Digits = SearchValues.Create(Alphabet);

    public static string Create(string prefix)
    {
        var digits = RandomNumberGenerator.GetString(Alphabet, 8);
        return $"{prefix}-{digits[..4]}-{digits[4..]}";
    }

#pragma warning disable CA1062 // An explicit null guard on prefix would change exception behavior.
    public static bool IsValid(string? value, string prefix) =>
        value is not null && value.Length == prefix.Length + 10 &&
        value.StartsWith(prefix + "-", StringComparison.Ordinal) && value[^5] == '-' &&
        value.AsSpan(prefix.Length + 1, 4).IndexOfAnyExcept(Digits) < 0 &&
        value.AsSpan(value.Length - 4).IndexOfAnyExcept(Digits) < 0;
#pragma warning restore CA1062
}
