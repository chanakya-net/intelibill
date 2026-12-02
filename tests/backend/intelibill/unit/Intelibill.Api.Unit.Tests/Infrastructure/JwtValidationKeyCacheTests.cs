using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using Azure;
using Azure.Security.KeyVault.Keys;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.Auth;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;

namespace Intelibill.Api.Unit.Tests.Infrastructure;

public sealed class JwtValidationKeyCacheTests
{
    private const string KeyName = "jwt-signing";
    private readonly KeyClient _vault = Substitute.For<KeyClient>();
    private readonly Clock _clock = new();

    [Fact]
    public void ValidationUsesInjectedPublicKeyAndRechecksEnabledVersions()
    {
        using var rsa = RSA.Create(2048);
        var options = new JwtOptions
        {
            Issuer = "merchant",
            KeyVaultKeyId = "https://vault.test/keys/" + KeyName,
            ValidationPublicKeys = new() { ["first"] = rsa.ExportSubjectPublicKeyInfoPem() },
        };
        var provider = new KeyVaultJwtValidationKeyProvider(options, _clock, _vault);
        var token = new JwtSecurityToken(issuer: options.Issuer);
        var peer = new JwtSecurityToken(issuer: "intelibill-licensing-entitlements");
        Assert.Empty(provider.Resolve("", peer, "foreign", new()));
        _vault.DidNotReceiveWithAnyArgs().GetPropertiesOfKeyVersions(default!);

        SetVersions(Properties("first"));
        var key = Assert.IsType<RsaSecurityKey>(Assert.Single(provider.Resolve("", token, "first", new())));
        Assert.Equal(rsa.ExportParameters(false).Modulus, key.Parameters.Modulus);
        Assert.Empty(provider.Resolve("", token, "unknown", new()));
        _vault.Received(1).GetPropertiesOfKeyVersions(KeyName);
        _vault.DidNotReceiveWithAnyArgs().GetKey(default!);

        using var rotated = RSA.Create(2048);
        var next = Properties("next");
        _vault.GetKey(KeyName, "next").Returns(Response.FromValue(
            KeyModelFactory.KeyVaultKey(next, new Azure.Security.KeyVault.Keys.JsonWebKey(rotated, false)),
            Substitute.For<Response>()));
        SetVersions(Properties("first"), next);
        _clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal("next", Assert.Single(provider.Resolve("", token, "next", new())).KeyId);
        Assert.Single(provider.Resolve("", token, "first", new()));

        var disabled = Properties("first");
        disabled.Enabled = false;
        SetVersions(disabled, next);
        _clock.Now += options.SigningKeyRefreshInterval;
        Assert.Empty(provider.Resolve("", token, "first", new()));
        Assert.Single(provider.Resolve("", token, "next", new()));
        _vault.Received(1).GetKey(KeyName, "next");
    }

    [Fact]
    public async Task BearerValidationAcceptsOnlyTokensSignedByTheEnabledKey()
    {
        using var rsa = RSA.Create(2048);
        using var other = RSA.Create(2048);
        var options = new JwtOptions
        {
            Issuer = "merchant",
            KeyVaultKeyId = "https://vault.test/keys/" + KeyName,
            ValidationPublicKeys = new() { ["first"] = rsa.ExportSubjectPublicKeyInfoPem() },
        };
        SetVersions(Properties("first"));
        var provider = new KeyVaultJwtValidationKeyProvider(options, _clock, _vault);
        var validation = new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = "merchant-api",
            ValidateIssuerSigningKey = true,
            IssuerSigningKeyResolver = provider.Resolve,
        };
        var handler = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler();
        string Issue(RSA signer) => handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = options.Issuer,
            Audience = validation.ValidAudience,
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(signer) { KeyId = "first" }, SecurityAlgorithms.RsaSha256),
        });

        Assert.True((await handler.ValidateTokenAsync(Issue(rsa), validation)).IsValid);
        Assert.False((await handler.ValidateTokenAsync(Issue(other), validation)).IsValid);
        _vault.Received(1).GetPropertiesOfKeyVersions(KeyName);
        _vault.DidNotReceiveWithAnyArgs().GetKey(default!);
    }

    private void SetVersions(params KeyProperties[] versions)
    {
        var page = Page<KeyProperties>.FromValues(versions, null, Substitute.For<Response>());
        _vault.GetPropertiesOfKeyVersions(KeyName).Returns(Pageable<KeyProperties>.FromPages([page]));
    }

    private static KeyProperties Properties(string version)
    {
        var vault = new Uri("https://vault.test");
        var properties = KeyModelFactory.KeyProperties(new Uri(vault, "/keys/" + KeyName + "/" + version),
            vault, KeyName, version, false, null, null, null, null);
        properties.Enabled = true;
        return properties;
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
