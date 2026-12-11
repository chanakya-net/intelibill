using System.Security.Cryptography;
using Azure;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>Licensing signs every delivery through Key Vault; the key itself is read once per recheck interval.</summary>
public sealed class LicensingVaultSigningTests
{
    private const string KeyName = "licensing-delivery";
    private const string KeyVersion = "v1";
    private static readonly byte[] Body = "{}"u8.ToArray();
    private readonly Clock _clock = new();

    [Fact]
    public async Task SigningReadsTheVaultKeyOncePerRecheckInterval()
    {
        using var rsa = RSA.Create(2048);
        var vault = new Vault(rsa);
        var transport = CreateTransport(vault);

        for (var index = 0; index < 3; index++)
        {
            var token = await transport.SignAsync(Body, CancellationToken.None);
            Assert.NotNull(Verify(token, rsa));
        }

        Assert.Equal(1, vault.KeyReads);
        Assert.Equal(1, vault.SigningClients);
        Assert.Equal(3, vault.Signatures);

        _clock.Now += LicensingVaultSigningKeys.RecheckInterval;
        Assert.NotNull(Verify(await transport.SignAsync(Body, CancellationToken.None), rsa));
        Assert.Equal(2, vault.KeyReads);
        Assert.Equal(1, vault.SigningClients);
    }

    [Fact]
    public async Task ADisabledVaultKeyStopsSigningAtTheNextRecheck()
    {
        using var rsa = RSA.Create(2048);
        var vault = new Vault(rsa);
        var transport = CreateTransport(vault);
        Assert.NotNull(await transport.SignAsync(Body, CancellationToken.None));

        vault.Enabled = false;
        _clock.Now += LicensingVaultSigningKeys.RecheckInterval;

        Assert.Null(await transport.SignAsync(Body, CancellationToken.None));
        Assert.Equal(1, vault.Signatures);
    }

    [Fact]
    public async Task ARefusedVaultKeyIsRecheckedSoonerThanAnAcceptedOne()
    {
        using var rsa = RSA.Create(2048);
        var vault = new Vault(rsa) { Enabled = false };
        var transport = CreateTransport(vault);
        Assert.Null(await transport.SignAsync(Body, CancellationToken.None));
        Assert.Null(await transport.SignAsync(Body, CancellationToken.None));
        Assert.Equal(1, vault.KeyReads);

        vault.Enabled = true;
        _clock.Now += LicensingVaultSigningKeys.RefusedRecheckInterval;

        Assert.NotNull(Verify(await transport.SignAsync(Body, CancellationToken.None), rsa));
        Assert.Equal(2, vault.KeyReads);
    }

    private LicensingEntitlementTransport CreateTransport(Vault vault)
    {
        var settings = new EntitlementTransportOptions
        {
            Enabled = true,
            PeerOrigin = "https://merchant.test",
            KeyVaultKeyId = $"https://unit.vault.azure.net/keys/{KeyName}/{KeyVersion}",
        };
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        return new LicensingEntitlementTransport(
            new FixedOptions(settings),
            new ConfigurationBuilder().Build(),
            new HostingEnvironment { EnvironmentName = "Production" },
            _clock,
            new LicensingVaultSigningKeys(_clock, (_, _) => vault));
#pragma warning restore CA2000
    }

    private VerifiedServiceAssertion? Verify(string? token, RSA rsa) =>
        SignedServiceAssertion.Verify(
            token,
            SignedServiceAssertion.LicensingDelivery,
            EntitlementSnapshotsV1.SnapshotPath,
            Body,
            _clock,
            key => key == KeyVersion ? rsa.ExportSubjectPublicKeyInfoPem() : null);

    private sealed class Vault(RSA rsa) : KeyClient
    {
        public bool Enabled { get; set; } = true;
        public int KeyReads { get; private set; }
        public int SigningClients { get; private set; }
        public int Signatures { get; private set; }

        public override Task<Response<KeyVaultKey>> GetKeyAsync(
            string name,
            string? version = null,
            CancellationToken cancellationToken = default)
        {
            KeyReads++;
            var vault = new Uri("https://unit.vault.azure.net");
            var properties = KeyModelFactory.KeyProperties(
                new Uri(vault, $"/keys/{name}/{version}"),
                vault,
                name,
                version,
                false,
                null,
                null,
                null,
                null);
            properties.Enabled = Enabled;
            var key = KeyModelFactory.KeyVaultKey(properties, new JsonWebKey(rsa, false));
            return Task.FromResult(Response.FromValue(key, null!));
        }

        public override CryptographyClient GetCryptographyClient(string keyName, string? keyVersion = null)
        {
            SigningClients++;
            return new Signer(rsa, () => Signatures++);
        }
    }

    private sealed class Signer(RSA rsa, Action signed) : CryptographyClient
    {
        public override Task<SignResult> SignDataAsync(
            SignatureAlgorithm algorithm,
            byte[] data,
            CancellationToken cancellationToken = default)
        {
            signed();
            var signature = rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return Task.FromResult(CryptographyModelFactory.SignResult(KeyName, signature, algorithm));
        }
    }

    private sealed class FixedOptions(EntitlementTransportOptions value) : IOptionsMonitor<EntitlementTransportOptions>
    {
        public EntitlementTransportOptions CurrentValue => value;
        public EntitlementTransportOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<EntitlementTransportOptions, string?> listener) => null;
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch.AddYears(60);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
