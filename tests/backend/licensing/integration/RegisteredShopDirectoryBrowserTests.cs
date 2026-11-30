using Xunit.Abstractions;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class RegisteredShopDirectoryBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [RegisteredShopBrowserFact]
    [Trait("Category", "Browser")]
    public async Task MerchantCreatesShopAndOnboardingReaderSelectsIt()
    {
        var evidence = Environment.GetEnvironmentVariable("SHOP_REGISTRATION_EVIDENCE_DIR")!;
        Directory.CreateDirectory(evidence);
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, browser: true, liveDelivery: true);
        fixture.Transport.AfterCommit = (request, response, _) =>
        {
            if (request.RequestUri!.AbsolutePath == Intelibill.Shared.Contracts.V1.ShopRegistrationV1.Path)
                output.WriteLine($"Registration delivery HTTP {(int)response.StatusCode}");
            return Task.CompletedTask;
        };
        var person = await AccessStatusFixture.SignInAsync(fixture.Hosts);
        using var client = person.Client;
        await EntitlementBrowserRun.WithWebAsync(fixture, person, person, Guid.Empty, evidence, "shop-registration", output,
            async (run, ct) =>
            {
                try
                {
                    await run.AssertPhaseAsync(fixture, "registration", ct);
                }
                finally
                {
                    output.WriteLine("Registration state: " + await fixture.MerchantScalarAsync(
                        "SELECT string_agg(state || ':' || attempts::text, ',') FROM shop_registration_outbox"));
                }
            });
        Assert.Equal(1L, await fixture.SourceScalarAsync("SELECT count(*) FROM registered_shops"));
        Assert.Equal(0L, await fixture.SourceScalarAsync("SELECT count(*) FROM current_shop_affiliations"));
    }
}

internal sealed class RegisteredShopBrowserFactAttribute : FactAttribute
{
    public RegisteredShopBrowserFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SHOP_REGISTRATION_EVIDENCE_DIR")))
            Skip = "Set SHOP_REGISTRATION_EVIDENCE_DIR after building both web applications.";
    }
}
