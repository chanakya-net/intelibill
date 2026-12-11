using System.Security.Cryptography;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Shared.Security;

public sealed class EntitlementTransportOptions
{
    public bool Enabled { get; init; }
    public string? PeerOrigin { get; init; }
    public string? LocalKeyId { get; init; }
    public string? LocalPrivateKeyPem { get; init; }
    public string? KeyVaultKeyId { get; init; }
    public string? ManagedIdentityClientId { get; init; }
    public Dictionary<string, string> PublicKeys { get; init; } = [with(StringComparer.Ordinal)];
    public Dictionary<string, string> RetiredPublicKeys { get; init; } = [with(StringComparer.Ordinal)];

    /// <summary>Seconds between a merchant's routine reconciliation requests for one shop, from 50 to one day.</summary>
    public int ReconciliationSeconds { get; init; } = 900;

    /// <summary>
    /// One interval after the queueing plus up to a tenth of it, spread by shop: 900 to 990 seconds at the default.
    /// Licensing retries an undelivered snapshot itself, so this scan only recovers one it gave up on.
    /// </summary>
    public DateTimeOffset NextReconciliationAt(Guid shop, DateTimeOffset queuedAt)
    {
        var interval = TimeSpan.FromSeconds(Math.Clamp(ReconciliationSeconds, 50, 86_400));
        return queuedAt + interval + interval / 50 * (shop.ToByteArray()[0] % 6);
    }

    public Uri? Origin(bool local) =>
        Enabled && Uri.TryCreate(PeerOrigin, UriKind.Absolute, out var uri) && uri.IsWellFormedOriginalString() &&
        uri.AbsolutePath == "/" && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0 &&
        (uri.Scheme == Uri.UriSchemeHttps || local && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) ? uri : null;

    public string? VerificationKey(string key, IEnumerable<string?> otherPurposeKeys) =>
        Enabled && !RetiredPublicKeys.ContainsKey(key) && PublicKeys.TryGetValue(key, out var pem) &&
        IsDistinct(pem, otherPurposeKeys.Append(LocalPrivateKeyPem)) ? pem : null;

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<string?> TrySignLocalAsync(ServiceAssertionPurpose purpose, string path, byte[] body,
        TimeProvider clock, bool local, IEnumerable<string?> otherPurposeKeys, CancellationToken ct)
#pragma warning restore IB1004
    {
        if (!CanSignLocally(local, otherPurposeKeys))
        {
            return null;
        }

        using var rsa = ReadRsa(LocalPrivateKeyPem!);
        return rsa is null ? null : await SignedServiceAssertion.SignAsync(purpose, LocalKeyId!, path, body, clock,
            (input, _) => ValueTask.FromResult(rsa.SignData(input, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)), ct);
    }

    public bool CanSignLocally(bool local, IEnumerable<string?> otherPurposeKeys) =>
        local && Enabled && KeyVaultKeyId is null && LocalPrivateKeyPem is { } pem &&
        MerchantBillingDelegationV1.IsKeyId(LocalKeyId) &&
        IsDistinct(pem, otherPurposeKeys.Concat(PublicKeys.Values).Concat(RetiredPublicKeys.Values));

#pragma warning disable CA1062 // An explicit null guard on otherKeys would change exception behavior.
    public static bool IsDistinct(string pem, IEnumerable<string?> otherKeys)
    {
        using var candidate = ReadRsa(pem);
        if (candidate is null)
        {
            return false;
        }

        var material = candidate.ExportSubjectPublicKeyInfo();
        foreach (var other in otherKeys)
        {
            using var rsa = other is null ? null : ReadRsa(other);
            if (rsa is not null && material.AsSpan().SequenceEqual(rsa.ExportSubjectPublicKeyInfo()))
            {
                return false;
            }
        }
        return true;
    }
#pragma warning restore CA1062

    private static RSA? ReadRsa(string pem)
    {
        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(pem);
            if (rsa.KeySize is >= 2048 and <= 4096)
            {
                return rsa;
            }
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException)
        {
            // A malformed configured key disables this trust path.
        }
        rsa.Dispose();
        return null;
    }
}
