using System.Net;
using System.Net.Http.Json;
using Intelibill.Shared.Contracts.V1;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

public sealed partial class CheckoutQuoteTests
{
    [Fact]
    public async Task ConcurrentAcceptancesFreezeOneCompletePackage()
    {
        await using var fixture = await StartCheckoutAsync(database, new BillingDelegationClock { Now = ShopTrialFixture.Start });
        var (payer, account, command) = await PrepareAsync(fixture);
        var creations = await Task.WhenAll(payer.Client.PostAsJsonAsync(OrdersPath(account), command),
            payer.Client.PostAsJsonAsync(OrdersPath(account), command));
        using var created = Assert.Single(creations, r => r.StatusCode == HttpStatusCode.Created);
        using var same = Assert.Single(creations, r => r.StatusCode == HttpStatusCode.OK);
        var quote = (await created.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!;
        Assert.Equal(quote, await same.Content.ReadFromJsonAsync<CheckoutQuoteV1>());
        var outcomes = await Task.WhenAll(payer.Client.PostAsJsonAsync(AcceptPath(quote), Accept(quote)),
            payer.Client.PostAsJsonAsync(AcceptPath(quote), Accept(quote)));
        using var accepted = Assert.Single(outcomes, r => r.StatusCode == HttpStatusCode.OK);
        using var refused = Assert.Single(outcomes, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(CheckoutOrdersV1.AlreadyAccepted, await CatalogueAdminFixture.CodeAsync(refused));
        Assert.Equal(1L, await fixture.CountAsync("checkout_order_acceptances"));
        Assert.Equal(1L, await fixture.CountAsync("checkout_order_shops"));

        var outsider = await SignInAsync(fixture.Hosts);
        using var forbidden = await outsider.Client.GetAsync($"{OrdersPath(account)}/{quote.OrderId:D}");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var receipt = (await accepted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!.Acceptance!;
        using var recovered = await payer.Client.GetAsync($"{OrdersPath(account)}/operations/accept/{receipt.OperationKey:D}");
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.Equal(receipt, (await recovered.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!.Acceptance);
        Assert.Equal(0L, await LicensingPostgreSqlFixture.ReadScalarAsync(fixture.Catalogue.Runtime,
            "SELECT count(*) FROM public.checkout_orders"));
        await AssertRetainedAsync(fixture, quote);
    }

    private static async Task AssertRetainedAsync(ShopTrialFixture fixture, CheckoutQuoteV1 quote)
    {
        foreach (var sql in new[]
        {
            "UPDATE checkout_orders SET amount_paise = 1",
            "DELETE FROM checkout_order_shops",
            // CASCADE: billing_document_versions references acceptances, and without it PostgreSQL refuses the
            // statement on that foreign key (0A000) before the retention trigger can.
            "TRUNCATE checkout_order_acceptances CASCADE",
        })
        {
            var failure = await Assert.ThrowsAsync<PostgresException>(() =>
                LicensingPostgreSqlFixture.ExecuteAsync(fixture.LicensingOwner, sql));
            Assert.Equal("55000", failure.SqlState);
        }
        await CheckoutOrderEvidenceAssertions.AssertWrittenFromQuoteAsync(fixture.LicensingOwner, quote);
        await AssertShopsNameTheirHeaderReplayAsync(fixture, quote);
    }

    // A shop row belongs to the header written with the same delegation use; another replay id is refused at commit.
    private static async Task AssertShopsNameTheirHeaderReplayAsync(ShopTrialFixture fixture, CheckoutQuoteV1 quote)
    {
        var foreign = await Assert.ThrowsAsync<PostgresException>(() =>
            LicensingPostgreSqlFixture.ExecuteAsync(fixture.LicensingOwner, $"""
                WITH header AS (
                    INSERT INTO checkout_orders (account_id, order_id, actor_id, operation_key, request_hash, replay_id,
                        term_id, quote_revision, amount_paise, shop_count, shop_hash, snapshot_hash, created_at, expires_at,
                        snapshot)
                    SELECT account_id, gen_random_uuid(), actor_id, gen_random_uuid(), request_hash, gen_random_uuid(),
                        term_id, quote_revision, amount_paise, shop_count, shop_hash, snapshot_hash, created_at, expires_at,
                        snapshot
                    FROM checkout_orders WHERE account_id = '{quote.AccountId:D}' AND order_id = '{quote.OrderId:D}'
                    RETURNING account_id, order_id)
                INSERT INTO checkout_order_shops (account_id, order_id, shop_id, shop_name, affiliation_request_id, replay_id)
                SELECT s.account_id, h.order_id, s.shop_id, s.shop_name, s.affiliation_request_id, gen_random_uuid()
                FROM checkout_order_shops s CROSS JOIN header h
                WHERE s.account_id = '{quote.AccountId:D}' AND s.order_id = '{quote.OrderId:D}'
                """));
        Assert.Equal("23503", foreign.SqlState);
        Assert.Equal("checkout_order_shops_order_replay_fkey", foreign.ConstraintName);
    }
}
