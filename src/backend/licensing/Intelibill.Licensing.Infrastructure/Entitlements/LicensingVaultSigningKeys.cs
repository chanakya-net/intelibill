using Azure.Identity;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;

namespace Intelibill.Licensing.Infrastructure.Entitlements;

public sealed record LicensingVaultKeyReference(Uri Vault, string Name, string Version, string? ManagedIdentityClientId);

/// <summary>
/// Keeps one vault client for the pinned delivery key, so a signature costs one vault call instead of a key read
/// plus a signature. The key is read again only when its recheck is due; Key Vault itself refuses to sign with a
/// version that was disabled in between.
/// </summary>
public sealed class LicensingVaultSigningKeys(TimeProvider clock, Func<Uri, string?, KeyClient> createClient) : IDisposable
{
    public static readonly TimeSpan RecheckInterval = TimeSpan.FromHours(6);
    public static readonly TimeSpan RefusedRecheckInterval = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Entry? _entry;

    public LicensingVaultSigningKeys(TimeProvider clock)
        : this(clock, CreateClient)
    {
    }

#pragma warning disable CA1062 // An explicit null guard on acceptsPublicKey and reference would change exception behavior.
    /// <summary>Returns the signing client, or null while the vault key is disabled, the wrong size or not accepted.</summary>
    public async Task<CryptographyClient?> ResolveAsync(
        LicensingVaultKeyReference reference,
        Func<string, bool> acceptsPublicKey,
        CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (Current(reference, now) is { } current)
        {
            return current.Signer;
        }

        await _gate.WaitAsync(ct);
        try
        {
            if (Current(reference, now) is { } refreshed)
            {
                return refreshed.Signer;
            }

            var next = await ReadAsync(reference, acceptsPublicKey, now, ct);
            _entry = next;
            return next.Signer;
        }
        finally
        {
            _gate.Release();
        }
    }
#pragma warning restore CA1062

    public void Dispose() => _gate.Dispose();

    private Entry? Current(LicensingVaultKeyReference reference, DateTimeOffset now) =>
        _entry is { } entry && entry.Reference == reference && now < entry.RecheckAt ? entry : null;

    private async Task<Entry> ReadAsync(
        LicensingVaultKeyReference reference,
        Func<string, bool> acceptsPublicKey,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var previous = _entry is { } entry && entry.Reference == reference ? entry : null;
        var client = previous?.Client ?? createClient(reference.Vault, reference.ManagedIdentityClientId);
        var key = (await client.GetKeyAsync(reference.Name, reference.Version, ct)).Value;
        using var rsa = key.Key.ToRSA();
        var accepted = key.Properties.Enabled is true
            && rsa.KeySize is >= 2048 and <= 4096
            && acceptsPublicKey(rsa.ExportSubjectPublicKeyInfoPem());
        if (!accepted)
        {
            return new Entry(reference, client, null, now + RefusedRecheckInterval);
        }

        var signer = previous?.Signer ?? client.GetCryptographyClient(reference.Name, reference.Version);
        return new Entry(reference, client, signer, now + RecheckInterval);
    }

    private static KeyClient CreateClient(Uri vault, string? managedIdentityClientId)
    {
        var identity = Guid.TryParse(managedIdentityClientId, out var clientId)
            ? ManagedIdentityId.FromUserAssignedClientId(clientId.ToString("D"))
            : ManagedIdentityId.SystemAssigned;
        return new KeyClient(vault, new ManagedIdentityCredential(identity));
    }

    private sealed record Entry(
        LicensingVaultKeyReference Reference,
        KeyClient Client,
        CryptographyClient? Signer,
        DateTimeOffset RecheckAt);
}
