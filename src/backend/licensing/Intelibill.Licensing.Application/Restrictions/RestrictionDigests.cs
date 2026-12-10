using System.Security.Cryptography;
using System.Text.Json;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>The lower-case SHA-256 of a value's JSON: the payload and impact digests of suspensions and reopenings.</summary>
internal static class RestrictionDigests
{
    internal static string Hash<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
