using System.Net;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Integration.Tests;

public sealed class RegisteredShopDirectoryBrowserTests(LicensingPostgreSqlFixture database, ITestOutputHelper output)
    : IClassFixture<LicensingPostgreSqlFixture>
{
#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [RegisteredShopBrowserFact]
    [Trait("Category", "Browser")]
    public async Task MerchantCreatesShopAndOnboardingReaderSelectsIt()
#pragma warning restore CA1506
    {
        var evidence = Environment.GetEnvironmentVariable("SHOP_REGISTRATION_EVIDENCE_DIR")!;
        Directory.CreateDirectory(evidence);
        await using var fixture = await EntitlementDeliveryFixture.StartAsync(database, browser: true, liveDelivery: true);
        // Accept signatures on a separate Kestrel replica. The reader's WebSocket stays on the original host.
        var settings = new Dictionary<string, string?>();
        fixture.Transport.AddSettings(settings, licensing: true);
        await using var receiver = new LicensingApiFactory(fixture.Trial.Catalogue.Runtime, clock: TimeProvider.System, settings: settings);
        receiver.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        using var replica = receiver.CreateClient();
        Assert.NotEqual(fixture.LicensingApi.BaseAddress, replica.BaseAddress);
        fixture.Transport.BeforeSend = request =>
        {
            if (request.RequestUri!.AbsolutePath == ShopRegistrationV1.Path)
            {
                request.RequestUri = new Uri(replica.BaseAddress!, ShopRegistrationV1.Path);
            }
        };
        fixture.Transport.AfterCommit = (request, response, _) =>
        {
            if (request.RequestUri!.AbsolutePath == ShopRegistrationV1.Path)
            {
                output.WriteLine($"Registration delivery HTTP {(int)response.StatusCode}");
            }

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
    public RegisteredShopBrowserFactAttribute(
        [System.Runtime.CompilerServices.CallerFilePath] string? sourceFilePath = null,
        [System.Runtime.CompilerServices.CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SHOP_REGISTRATION_EVIDENCE_DIR")))
        {
            Skip = "Set SHOP_REGISTRATION_EVIDENCE_DIR after building both web applications.";
        }
    }
}
