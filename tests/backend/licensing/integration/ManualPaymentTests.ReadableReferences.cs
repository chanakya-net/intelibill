using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class ManualPaymentTests
{
    [Theory]
    [InlineData("support")]
    [InlineData("security-administrator")]
    public async Task RestrictedDiscoveryHidesUnrelatedAffiliatedAccounts(string capability)
    {
        await using var renewal = await RefundApprovalTests.StartAsync(database, RefundApprovalTests.Instant, Settings);
        var fixture = renewal.Checkout;
        var (_, account, _, _) = await fixture.AcceptedQuoteAsync(1);
        var catalogue = fixture.Trial.Catalogue;
        using var platform = await catalogue.SignInOwnerAsync();
        const string email = "lookup-reviewer@example.test";
        var seed = await catalogue.EnrollOperatorAsync(platform, email);
        await CatalogueAdminFixture.GrantAsync(platform, email, capability);
        using var reader = await catalogue.SignInOperatorAsync(seed, email);
        foreach (var purpose in new[] { "device-permits", "timeline", "suspension" })
        {
            using var response = await ComplimentaryGrantFixture.PostAsync(reader, "/api/admin/lookups/billing-accounts",
                new { purpose, query = "" });
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
            var page = await response.Content.ReadFromJsonAsync<BillingLookupPageV1>();
            Assert.DoesNotContain(page!.Items, row => row.Id == account);
        }
        using var refused = await ComplimentaryGrantFixture.PostAsync(reader, "/api/admin/lookups/billing-accounts",
            new { purpose = "manual-payment", query = account.ToString("D") });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task DuplicateAccountNamesPageAcrossAReferenceCollisionWithoutRepeatingRows()
    {
        await using var renewal = await RefundApprovalTests.StartAsync(database, RefundApprovalTests.Instant, Settings);
        var fixture = renewal.Checkout;
        using var billing = await SignInBillingAsync(fixture);
        var payer = await AccessStatusFixture.SignInAsync(fixture.Hosts);
        const string name = "同一支店";
        await AccessStatusFixture.CreateAccountAsync(payer.Client, name);
        var first = await AccountLookupAsync(billing, name);
        var existing = Assert.Single(first.Items);
        Assert.True(BusinessReferences.IsValid(existing.Reference, "ACC"));
        var rewrite = await Assert.ThrowsAsync<Npgsql.PostgresException>(() =>
            LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
                BEGIN;
                ALTER TABLE public.billing_accounts NO FORCE ROW LEVEL SECURITY;
                UPDATE public.billing_accounts SET business_reference=public.random_billing_reference('ACC') WHERE id='{existing.Id:D}';
                COMMIT;
                """));
        Assert.Equal("55000", rewrite.SqlState);
        await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Hosts.LicensingOwner, $"""
            CREATE SEQUENCE public.fixture_reference_collision;
            GRANT USAGE ON SEQUENCE public.fixture_reference_collision TO licensing_runtime;
            ALTER TABLE public.billing_accounts ALTER COLUMN business_reference SET DEFAULT
              CASE WHEN nextval('public.fixture_reference_collision')=1 THEN '{existing.Reference}'
                   ELSE public.random_billing_reference('ACC') END;
            """);
        for (var index = 0; index < BillingLookupsV1.PageSize; index++)
        {
            await LicensingPostgreSqlFixture.ExecuteAsync(fixture.Delivery.MerchantDb, "TRUNCATE public.rate_limit_buckets");
            await AccessStatusFixture.CreateAccountAsync(payer.Client, name);
        }
        var page = await AccountLookupAsync(billing, name);
        Assert.Equal(BillingLookupsV1.PageSize, page.Items.Length);
        Assert.NotNull(page.NextCursor);
        var last = await AccountLookupAsync(billing, name, page.NextCursor);
        Assert.Single(last.Items);
        Assert.Null(last.NextCursor);
        var all = page.Items.Concat(last.Items).ToArray();
        Assert.Equal(26, all.DistinctBy(row => row.Reference).Count());
        Assert.Equal(26, all.DistinctBy(row => row.Id).Count());
        using var changed = await ComplimentaryGrantFixture.PostAsync(billing, "/api/admin/lookups/billing-accounts",
            new { purpose = "documents", query = name, after = page.NextCursor });
        Assert.Equal(HttpStatusCode.BadRequest, changed.StatusCode);
    }

    private static async Task<BillingLookupPageV1> AccountLookupAsync(SessionRefreshCookieBrowser billing, string query,
        string? after = null)
    {
        using var response = await ComplimentaryGrantFixture.PostAsync(billing, "/api/admin/lookups/billing-accounts",
            new { purpose = "manual-payment", query, after });
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<BillingLookupPageV1>())!;
    }

    [Fact]
    public async Task FinanceLookupBindsAcceptedOrderAndBatchDescriptionToItsAccount()
    {
        await using var renewal = await RefundApprovalTests.StartAsync(database, RefundApprovalTests.Instant, Settings);
        var fixture = renewal.Checkout;
        var (payer, account, _, quote) = await fixture.AcceptedQuoteAsync(1);
        using var billing = await SignInBillingAsync(fixture);
        using var accounts = await ComplimentaryGrantFixture.PostAsync(billing, "/api/admin/lookups/billing-accounts",
            new { purpose = "manual-payment", query = "" });
        Assert.True(accounts.StatusCode == HttpStatusCode.OK, await accounts.Content.ReadAsStringAsync());
        var page = await accounts.Content.ReadFromJsonAsync<BillingLookupPageV1>();
        var selected = Assert.Single(page!.Items, row => row.Id == account);
        Assert.True(BusinessReferences.IsValid(selected.Reference, "ACC"));
        using var orders = await ComplimentaryGrantFixture.PostAsync(billing, $"/api/admin/accounts/{account}/lookups/orders",
            new { purpose = "manual-payment", query = quote.Reference });
        Assert.True(orders.StatusCode == HttpStatusCode.OK, await orders.Content.ReadAsStringAsync());
        var order = Assert.Single((await orders.Content.ReadFromJsonAsync<BillingLookupPageV1>())!.Items);
        Assert.Equal(quote.OrderId, order.Id);
        Assert.Equal(quote.AmountPaise, order.AmountPaise);
        var second = await AccessStatusFixture.CreateAccountAsync(payer.Client, selected.Name);
        var targets = new[] { new { accountId = account, orderId = quote.OrderId }, new { accountId = second, orderId = quote.OrderId } };
        using var batch = await ComplimentaryGrantFixture.PostAsync(
            billing,
            "/api/admin/lookups/descriptors",
            new { purpose = "money-report", targets });
        Assert.True(batch.StatusCode == HttpStatusCode.OK, await batch.Content.ReadAsStringAsync());
        var items = (await batch.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.Equal(
            quote.Reference,
            items.Single(i => i.GetProperty("accountId").GetGuid() == account).GetProperty("orderReference").GetString());
        Assert.Null(items.Single(i => i.GetProperty("accountId").GetGuid() == second).GetProperty("orderReference").GetString());
    }
}
