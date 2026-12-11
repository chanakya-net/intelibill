using System.Security.Cryptography;
using Azure.Security.KeyVault.Keys;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Intelibill.Infrastructure.Services.Auth;

/// <summary>Reuses immutable public keys while periodically checking which versions Key Vault still enables.</summary>
public sealed class KeyVaultJwtValidationKeyProvider
{
    private static readonly TimeSpan MissRefreshInterval = TimeSpan.FromSeconds(30);
    private readonly Lock _gate = new();
    private readonly JwtOptions _options;
    private readonly KeyClient _client;
    private readonly string _keyName;
    private readonly TimeProvider _clock;
    private Dictionary<string, SecurityKey> _enabled = [];
    private DateTimeOffset _refreshAt;
    private DateTimeOffset _retryMissAt;

#pragma warning disable CA1062 // An explicit null guard on options would change exception behavior.
    public KeyVaultJwtValidationKeyProvider(IOptions<JwtOptions> options, TimeProvider clock)
        : this(options.Value, clock, CreateClient(options.Value))
    {
    }
#pragma warning restore CA1062

    internal KeyVaultJwtValidationKeyProvider(JwtOptions options, TimeProvider clock, KeyClient client)
    {
        _options = options;
        _clock = clock;
        _client = client;
        _keyName = new Uri(options.KeyVaultKeyId!).AbsolutePath.Trim('/').Split('/')[1];
    }

#pragma warning disable CA1062 // An explicit null guard on securityToken would change exception behavior.
#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    public IEnumerable<SecurityKey> Resolve(string token, SecurityToken securityToken, string? kid, TokenValidationParameters parameters)
    {
        // An unverified issuer may rule a key out. Signature, issuer, audience and lifetime validation still govern acceptance.
        if (!string.Equals(securityToken.Issuer, _options.Issuer, StringComparison.Ordinal))
        {
            return [];
        }

        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            var missing = kid is not null && !_enabled.ContainsKey(kid);
            if (now >= _refreshAt || (missing && now >= _retryMissAt))
            {
                _retryMissAt = now + MissRefreshInterval;
                _enabled = ReadEnabledKeys();
                _refreshAt = now + _options.SigningKeyRefreshInterval;
            }

            if (kid is null)
            {
                return _enabled.Values;
            }

            return _enabled.TryGetValue(kid, out var key) ? [key] : [];
        }
    }
#pragma warning restore IDE0060
#pragma warning restore CA1062

    private Dictionary<string, SecurityKey> ReadEnabledKeys()
    {
        Dictionary<string, SecurityKey> enabled = [];
        foreach (var properties in _client.GetPropertiesOfKeyVersions(_keyName))
        {
            if (properties.Enabled == true)
            {
                var version = properties.Version;
                enabled.Add(version, _enabled.TryGetValue(version, out var cached) ? cached : ReadPublicKey(version));
            }
        }
        return enabled;
    }

    private RsaSecurityKey ReadPublicKey(string version)
    {
        if (_options.ValidationPublicKeys.TryGetValue(version, out var pem))
        {
            var fields = PemEncoding.Find(pem);
            if (!pem.AsSpan(fields.Label).SequenceEqual("PUBLIC KEY"))
            {
                throw new CryptographicException("JWT verification requires a public key PEM.");
            }

            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(pem[fields.Base64Data]), out _);
            return new RsaSecurityKey(rsa.ExportParameters(false)) { KeyId = version };
        }

        using var vaultKey = _client.GetKey(_keyName, version).Value.Key.ToRSA();
        return new RsaSecurityKey(vaultKey.ExportParameters(false)) { KeyId = version };
    }

    private static KeyClient CreateClient(JwtOptions options)
    {
        var uri = new Uri(options.KeyVaultKeyId!);
        return new KeyClient(new Uri(uri.GetLeftPart(UriPartial.Authority)), AzureCredentials.Create(options.ManagedIdentityClientId));
    }
}
