using System.Security.Cryptography;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Restrictions;

/// <summary>
/// The lower-case SHA-256 of a value's JSON in the entitlement snapshot form: the request, scope and work digests of shop
/// closures and of the merchant consent a reopening checks.
/// </summary>
internal static class ShopClosureDigests
{
    internal static string Digest<T>(T input) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input, EntitlementSnapshotsV1.Json)));
}
