using System.Text.Json;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Shared.Contracts.V1;
using Npgsql;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// A checkout order's header columns, snapshot, shop rows and frozen trial sources are written from one quote and its
/// source. These assertions read them back and prove they still agree, which the dropped checkout triggers used to
/// recompute on every insert.
/// </summary>
internal static class CheckoutOrderEvidenceAssertions
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static async Task AssertWrittenFromQuoteAsync(NpgsqlConnectionStringBuilder owner, CheckoutQuoteV1 quote)
    {
        var text = (string?)await LicensingPostgreSqlFixture.ReadScalarAsync(owner, $"""
            SELECT json_build_object('reference', o.business_reference, 'snapshot', o.snapshot, 'accountId',
                o.account_id, 'orderId', o.order_id,
                'termId', o.term_id, 'revision', o.quote_revision, 'amountPaise', o.amount_paise,
                'shopCount', o.shop_count, 'shopHash', o.shop_hash, 'snapshotHash', o.snapshot_hash,
                'createdAt', o.created_at, 'expiresAt', o.expires_at,
                'shops', (SELECT coalesce(json_agg(s.shop_id ORDER BY s.shop_id), '[]') FROM public.checkout_order_shops s
                    WHERE s.account_id = o.account_id AND s.order_id = o.order_id AND s.replay_id = o.replay_id),
                'trials', (SELECT coalesce(json_agg(json_build_object('shopId', t.shop_id, 'termId', t.trial_term_id,
                        'revision', t.revision, 'endsAt', t.ends_at) ORDER BY t.shop_id), '[]')
                    FROM public.checkout_trial_sources t WHERE t.account_id = o.account_id AND t.order_id = o.order_id))::text
            FROM public.checkout_orders o
            WHERE o.account_id = '{quote.AccountId:D}' AND o.order_id = '{quote.OrderId:D}'
            """);
        Assert.NotNull(text);
        using var document = JsonDocument.Parse(text);
        var row = document.RootElement;
        var snapshot = row.GetProperty("snapshot").Deserialize<CheckoutQuoteV1>(Json)!;
        Assert.Equal(quote.Reference, row.GetProperty("reference").GetString());
        Assert.Equal(quote with { Acceptance = null, Reference = null }, snapshot);
        AssertColumns(row, snapshot);

        var shops = row.GetProperty("shops").EnumerateArray().Select(shop => shop.GetGuid()).ToArray();
        Assert.Equal(snapshot.ShopCount, shops.Length);
        Assert.Equal(snapshot.ShopHash, CheckoutOrdersV1.ShopHash(shops));
        var trials = row.GetProperty("trials").Deserialize<CheckoutTrialSource[]>(Json)!;
        if (snapshot.FreshStart is null)
        {
            Assert.Empty(trials);
        }
        else
        {
            Assert.Equal(snapshot.FreshStart, new CheckoutSource([], null, trials).FreshStart());
        }
    }

    private static void AssertColumns(JsonElement row, CheckoutQuoteV1 snapshot)
    {
        Assert.Equal(snapshot.AccountId, row.GetProperty("accountId").GetGuid());
        Assert.Equal(snapshot.OrderId, row.GetProperty("orderId").GetGuid());
        Assert.Equal(snapshot.TermId, row.GetProperty("termId").Deserialize<Guid?>(Json));
        Assert.Equal(snapshot.Revision, row.GetProperty("revision").GetInt32());
        Assert.Equal(snapshot.AmountPaise, row.GetProperty("amountPaise").GetInt64());
        Assert.Equal(snapshot.ShopCount, row.GetProperty("shopCount").GetInt32());
        Assert.Equal(snapshot.ShopHash, row.GetProperty("shopHash").GetString());
        Assert.Equal(snapshot.SnapshotHash, row.GetProperty("snapshotHash").GetString());
        Assert.Equal(snapshot.SnapshotHash, CheckoutOrdersV1.SnapshotHash(snapshot));
        Assert.Equal(snapshot.CreatedAt, row.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal(snapshot.ExpiresAt, row.GetProperty("expiresAt").GetDateTimeOffset());
    }
}
