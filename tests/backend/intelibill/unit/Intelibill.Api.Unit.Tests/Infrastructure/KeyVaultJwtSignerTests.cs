using System.Security.Cryptography;
using Azure;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.Auth;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

public sealed class KeyVaultJwtSignerTests
{
    private const string KeyName = "jwt-signing";
    private readonly Clock _clock = new();

    [Fact]
    public async Task SameVersionRefreshReusesCryptographyClientAndRotationReplacesIt()
    {
        using var firstKey = RSA.Create(2048);
        using var secondKey = RSA.Create(2048);
        var vault = new FakeKeyClient("v1", firstKey);
        var options = new JwtOptions
        {
            Issuer = "merchant",
            Audience = "merchant-api",
            SigningMode = JwtSigningMode.KeyVault,
            KeyVaultKeyId = "https://vault.test/keys/" + KeyName,
            SigningKeyRefreshInterval = TimeSpan.FromMinutes(60),
        };
        using var signer = new KeyVaultJwtSigner(options, _clock, vault);

        Assert.Equal("v1", await signer.GetKeyIdAsync());
        var firstSig = await signer.SignAsync("header.payload"u8.ToArray());
        Assert.NotEmpty(firstSig);
        Assert.Equal(1, vault.KeyReads);
        Assert.Equal(1, vault.CryptoClientsCreated);
        Assert.Equal(1, vault.Signatures);

        // Before refresh interval: neither GetKeyAsync nor GetCryptographyClient is called again.
        _clock.Now += TimeSpan.FromMinutes(30);
        Assert.Equal("v1", await signer.GetKeyIdAsync());
        await signer.SignAsync("header.payload2"u8.ToArray());
        Assert.Equal(1, vault.KeyReads);
        Assert.Equal(1, vault.CryptoClientsCreated);
        Assert.Equal(2, vault.Signatures);

        // After refresh interval with unchanged version: GetKeyAsync runs, CryptographyClient is reused.
        _clock.Now += TimeSpan.FromMinutes(30);
        Assert.Equal("v1", await signer.GetKeyIdAsync());
        await signer.SignAsync("header.payload3"u8.ToArray());
        Assert.Equal(2, vault.KeyReads);
        Assert.Equal(1, vault.CryptoClientsCreated);
        Assert.Equal(3, vault.Signatures);

        // After rotation to v2: a new CryptographyClient is created for the new version.
        vault.SetCurrent("v2", secondKey);
        _clock.Now += TimeSpan.FromMinutes(60);
        Assert.Equal("v2", await signer.GetKeyIdAsync());
        await signer.SignAsync("header.payload4"u8.ToArray());
        Assert.Equal(3, vault.KeyReads);
        Assert.Equal(2, vault.CryptoClientsCreated);
        Assert.Equal(4, vault.Signatures);
    }

    private sealed class FakeKeyClient(string version, RSA rsa) : KeyClient
    {
        private string _version = version;
        private RSA _rsa = rsa;

        public int KeyReads { get; private set; }
        public int CryptoClientsCreated { get; private set; }
        public int Signatures { get; private set; }

        public void SetCurrent(string version, RSA rsa)
        {
            _version = version;
            _rsa = rsa;
        }

        public override Task<Response<KeyVaultKey>> GetKeyAsync(
            string name,
            string? version = null,
            CancellationToken cancellationToken = default)
        {
            KeyReads++;
            var vault = new Uri("https://vault.test");
            var properties = KeyModelFactory.KeyProperties(
                new Uri(vault, $"/keys/{name}/{_version}"),
                vault,
                name,
                _version,
                false,
                null,
                null,
                null,
                null);
            properties.Enabled = true;
            var key = KeyModelFactory.KeyVaultKey(properties, new JsonWebKey(_rsa, false));
            return Task.FromResult(Response.FromValue(key, null!));
        }

        public override CryptographyClient GetCryptographyClient(string keyName, string? keyVersion = null)
        {
            CryptoClientsCreated++;
            var currentRsa = _rsa;
            return new FakeCryptographyClient(keyName, currentRsa, () => Signatures++);
        }
    }

    private sealed class FakeCryptographyClient(string keyName, RSA rsa, Action onSign) : CryptographyClient
    {
        public override Task<SignResult> SignDataAsync(
            SignatureAlgorithm algorithm,
            byte[] data,
            CancellationToken cancellationToken = default)
        {
            onSign();
            var signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return Task.FromResult(CryptographyModelFactory.SignResult(keyName, signature, algorithm));
        }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch.AddYears(60);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
