using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class OwnershipTransferTests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task OwnerInitiatesTransfer_RecipientMustAcceptBeforeOwnerChanges()
    {
        await using var host = await StartAsync();
        var owner = await host.SignInAsync();
        var named = await host.SignInAsync();
        var account = await CreateAccountAsync(owner.Client);

        using var issue = await IssueAsync(owner.Client, account, named.Email);
        Assert.Equal(HttpStatusCode.Accepted, issue.StatusCode);
        var roster = await owner.Client.GetFromJsonAsync<JsonElement>(Path($"/api/billing/accounts/{account:D}/members"));
        var current = Assert.Single(roster.GetProperty("members").EnumerateArray());
        Assert.True(current.GetProperty("isCurrent").GetBoolean());
        Assert.Equal("Owner", current.GetProperty("role").GetString());
    }

    private async Task<TransferHost> StartAsync(AccountFenceArrival? arrival = null, LicensingSlotLease? slot = null)
    {
        var ownsSlot = slot is null;
        var leasedSlot = slot ?? await database.AcquireSlotAsync();
        BillingDelegationFixture? fixture = null;
        DirectoryInfo? keys = null;
        try
        {
            await database.PrepareMerchantAsync(leasedSlot);
            // Cases share a disposable merchant database per slot and TestServer address, so start each case
            // with its own real rate-limit budget.
            await LicensingPostgreSqlFixture.ExecuteAsync(
                database.Bootstrap(LicensingPostgreSqlFixture.MerchantDatabase, leasedSlot),
                "TRUNCATE public.rate_limit_buckets");
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            fixture = await BillingDelegationFixture.CreateAsync(database, leasedSlot);
#pragma warning restore CA2000
            fixture.Clock.Now = BillingAccountsFixture.WholeSecondNow();
            keys = Directory.CreateTempSubdirectory("intelibill-ownership-transfer-keys-");
            var settings = fixture.LicensingSettings();
            settings["AdminBootstrap:DataProtectionKeyDirectory"] = keys.FullName;
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
            var licensing = BillingAccountsFixture.LicensingApi(fixture,
                configure: arrival is null ? null : arrival.Configure, settings: settings);
#pragma warning restore CA2000
#pragma warning disable CA2000 // Keep the transport alive for its consuming client or fixture.
            var merchant = fixture.MerchantApi(handler: () => licensing.Server.CreateHandler(),
                configure: services => services.AddSingleton<TimeProvider>(fixture.Clock));
#pragma warning restore CA2000
            return new TransferHost(fixture, licensing, merchant, keys, settings, leasedSlot, ownsSlot);
        }
        catch
        {
            if (fixture is not null)
            {
                await fixture.DisposeAsync();
            }

            keys?.Delete(recursive: true);
            if (ownsSlot)
            {
                leasedSlot.Dispose();
            }

            throw;
        }
    }

    private static async Task<Guid> CreateAccountAsync(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync(Path("/api/billing/accounts"),
            new { operationKey = Guid.NewGuid(), name = "Billing transfer fixture" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await JsonAsync(response)).GetProperty("accountId").GetGuid();
    }

    private static Task<HttpResponseMessage> IssueAsync(HttpClient client, Guid account, string email, int version = 1, Guid? key = null) =>
        client.PostAsJsonAsync(Path($"/api/billing/accounts/{account:D}/ownership-transfers"),
            new
            {
                operationKey = key ?? Guid.NewGuid(),
                expectedVersion = version,
                recipientKind = "email",
                recipient = email,
                reason = "Responsibility handover",
                confirmTransfer = true
            });

    private static Task<JsonElement> JsonAsync(HttpResponseMessage response) => response.Content.ReadFromJsonAsync<JsonElement>();
    private static Uri Path(string path) => new(path, UriKind.Relative);

    private sealed class TransferHost(
        BillingDelegationFixture fixture,
        LicensingApiFactory licensing,
        MerchantStartupProbeFactory merchant,
        DirectoryInfo keys,
        Dictionary<string, string?> settings,
        LicensingSlotLease slot,
        bool ownsSlot) : IAsyncDisposable
    {
        private readonly List<HttpClient> _clients = [];
        public BillingDelegationFixture Fixture => fixture;
        public LicensingApiFactory Licensing => licensing;
        internal LicensingSlotLease Slot => slot;
        public LicensingApiFactory Replica(AccountFenceArrival arrival) =>
            BillingAccountsFixture.LicensingApi(fixture, configure: arrival.Configure, settings: settings);

        public async Task<(Guid Actor, string Email, HttpClient Client)> SignInAsync()
        {
            var client = merchant.CreateClient();
            _clients.Add(client);
            var email = BillingAccountsFixture.UniqueEmail();
            var actor = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, email);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer", await BillingDelegationTests.LoginAsync(client, email));
            return (actor, email, client);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                _clients.ForEach(client => client.Dispose());
                await merchant.DisposeAsync();
                await licensing.DisposeAsync();
                await fixture.DisposeAsync();
                keys.Delete(recursive: true);
            }
            finally
            {
                if (ownsSlot)
                {
                    slot.Dispose();
                }
            }
        }
    }
}
