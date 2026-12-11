using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class BillingAccountsTests(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    private static readonly Uri MerchantAccounts = new("/api/billing/accounts", UriKind.Relative);

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
    [Fact]
    public async Task MerchantOrigin_CreatesAndListsThroughDelegation()
#pragma warning restore CA1506
    {
        await using var fixture = await BillingDelegationFixture.CreateAsync(database);
        await database.PrepareMerchantAsync(fixture.Slot!);
        fixture.Clock.Now = BillingAccountsFixture.WholeSecondNow();
        await using var licensing = BillingAccountsFixture.LicensingApi(fixture);
        await using var merchant = fixture.MerchantApi(handler: () => licensing.Server.CreateHandler(),
            configure: services => services.AddSingleton<TimeProvider>(fixture.Clock));
        using var client = merchant.CreateClient();
        var email = BillingAccountsFixture.UniqueEmail();
        var actor = await BillingDelegationTests.SeedMerchantAsync(merchant.Services, email);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", await BillingDelegationTests.LoginAsync(client, email));

        using var empty = await client.GetAsync(MerchantAccounts);
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.True(empty.Headers.CacheControl?.NoStore);
        Assert.Empty((await empty.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accounts").EnumerateArray());

        var operationKey = Guid.NewGuid();
        using var created = await client.PostAsJsonAsync(MerchantAccounts, new { operationKey, name = "  Acme Billing  " });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(created.Headers.CacheControl?.NoStore);
        var account = await created.Content.ReadFromJsonAsync<JsonElement>();
        var accountId = account.GetProperty("accountId").GetGuid();
        Assert.Equal("Acme Billing", account.GetProperty("name").GetString());
        Assert.Equal("Owner", account.GetProperty("role").GetString());
        Assert.Equal(fixture.Clock.Now, account.GetProperty("createdAt").GetDateTimeOffset());
        Assert.True(BusinessReferences.IsValid(account.GetProperty("reference").GetString(), "ACC"));
        Assert.Equal(5, account.EnumerateObject().Count());

        using var retried = await client.PostAsJsonAsync(MerchantAccounts, new { operationKey, name = "Acme Billing" });
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal(account.GetRawText(), (await retried.Content.ReadFromJsonAsync<JsonElement>()).GetRawText());

        using var listed = await client.GetAsync(MerchantAccounts);
        var accounts = (await listed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("accounts");
        Assert.Equal(account.GetRawText(), Assert.Single(accounts.EnumerateArray()).GetRawText());

        using var access = await client.GetAsync(new Uri($"/api/billing/accounts/{accountId:D}/access", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, access.StatusCode);

        var rows = await BillingAccountsFixture.ReadAccountRowsAsync(database, fixture);
        Assert.Equal([new BillingAccountsFixture.OwnerRow(accountId, actor, 1, 1)], rows);
    }
}
