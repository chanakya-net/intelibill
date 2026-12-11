using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Checkout clock + local simulator payments + the real signed entitlement transport with manual pumps.
/// Licensing and merchant each keep their own PostgreSQL database.
/// </summary>
internal sealed class SimulatorPurchaseFixture(EntitlementDeliveryFixture delivery, BillingDelegationClock checkout) : IAsyncDisposable
{
    internal static readonly DateTimeOffset WholeSecondStart = Utc("2027-02-10T00:00:01Z");

    internal static readonly Dictionary<string, string?> SimulatorSettings = new()
    {
        ["Payments:Mode"] = "LocalSimulator",
        ["Payments:ReconcileInBackground"] = "false",
    };

    /// <summary>Runtime grants the checkout fixture applies to its licensing database.</summary>
    internal const string RuntimeGrant = """
        GRANT SELECT ON public.current_shop_affiliations TO licensing_runtime;
        GRANT SELECT, INSERT ON public.coverage_transfer_approvals, public.coverage_transfer_progress,
            public.coverage_transfer_bindings TO licensing_runtime;
        GRANT SELECT, INSERT ON public.billing_document_versions TO licensing_runtime;
        GRANT SELECT, INSERT, UPDATE ON public.coverage_replacement_exceptions,
            public.coverage_replacement_exception_approvals TO licensing_runtime;
        GRANT SELECT, INSERT ON public.paid_slot_handoffs TO licensing_runtime;
        GRANT SELECT, INSERT, UPDATE ON public.coverage_replacements TO licensing_runtime;
        GRANT SELECT, INSERT, UPDATE ON public.coverage_slot_assignments TO licensing_runtime;
        GRANT SELECT, INSERT ON public.coverage_slot_assignment_deliveries TO licensing_runtime;
        GRANT SELECT, INSERT ON public.capacity_change_quotes, public.capacity_change_quote_shops TO licensing_runtime;
        GRANT SELECT, INSERT, UPDATE ON public.capacity_increases TO licensing_runtime;
        GRANT SELECT, INSERT ON public.capacity_reduction_previews, public.capacity_reduction_preview_shops,
            public.scheduled_capacity_reduction_shops, public.scheduled_capacity_reduction_resolutions TO licensing_runtime;
        GRANT SELECT, INSERT, UPDATE ON public.scheduled_capacity_reductions TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.due_transfer_applications(timestamptz) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.due_scheduled_capacity_reductions(timestamptz) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.claim_refund(timestamptz,uuid), public.start_refund_send(uuid,
            timestamptz), public.finish_refund(uuid,timestamptz,text,text,text),
            public.refund_outcome(uuid,uuid), public.refund_finance_observation(uuid,uuid),
                public.recheck_refund(uuid,uuid,timestamptz,text),
            public.receive_refund_hint(uuid,text,text,text,text,text,text,text,text,bytea,bytea,timestamptz) TO licensing_runtime;
        GRANT SELECT,INSERT ON public.development_gateway_refunds TO licensing_runtime;
        GRANT SELECT ON public.development_refund_controls TO licensing_runtime;
        GRANT SELECT ON public.refund_attempts, public.refund_applications, public.applied_refund_decisions TO licensing_runtime;
        GRANT SELECT, INSERT ON public.plan_switch_credit_allocations TO licensing_runtime;
        GRANT SELECT, INSERT ON public.refund_approvals, public.refund_access_decisions TO licensing_runtime;
        GRANT SELECT, INSERT, UPDATE, DELETE ON public.checkout_orders, public.checkout_order_shops,
            public.checkout_order_acceptances, public.payment_attempts, public.payment_attempt_sessions,
            public.payment_events, public.verified_payments, public.payment_fulfilments, public.payment_fulfilment_shops,
            public.payment_fulfilment_deliveries, public.development_gateway_sessions, public.development_gateway_payments,
            public.development_gateway_controls, public.manual_payment_receipts, public.checkout_trial_sources,
            public.paid_fresh_starts, public.payment_trial_conversions, public.payment_restoration_holds,
            public.payment_provider_routing, public.payment_provider_selections, public.payment_routing_events,
                public.payment_provider_bindings,
            public.payment_confirmations, public.service_restoration_adjustments, public.unmatched_payments, public.payment_review_decisions
            TO licensing_runtime;
        GRANT SELECT, INSERT ON public.operational_restrictions, public.operational_restriction_deliveries,
            public.operational_restriction_releases, public.operational_restriction_release_deliveries TO licensing_runtime;
        GRANT SELECT ON public.active_operational_restrictions TO licensing_runtime;
        GRANT SELECT, INSERT ON public.operational_closures, public.operational_closure_targets,
            public.operational_closure_proposals, public.operational_closure_consent_notices TO licensing_runtime;
        GRANT SELECT, INSERT ON public.operational_closure_reopenings TO licensing_runtime;
        GRANT SELECT ON public.active_operational_closure_targets, public.applied_entitlement_shop_receipts TO licensing_runtime;
        GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO licensing_runtime;
        REVOKE ALL ON SEQUENCE public.billing_finance_cursor_revision_seq FROM licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.receive_gateway_inbox_event(uuid,text,text,text,text,text,text,text,
            text,bytea,bytea,timestamptz) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.claim_gateway_inbox_event(timestamptz,uuid) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.lock_gateway_inbox_event(uuid,uuid,timestamptz) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.finish_gateway_inbox_event(uuid,uuid,timestamptz,text,text,boolean) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.claim_pending_payment(timestamptz,uuid) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.lock_pending_payment(uuid,timestamptz) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.finish_pending_payment(uuid,timestamptz,boolean) TO licensing_runtime;
        GRANT EXECUTE ON FUNCTION public.complete_pending_payment() TO licensing_runtime;
        """;

    internal EntitlementDeliveryFixture Delivery { get; } = delivery;
    internal ShopTrialFixture Trial => Delivery.Trial;
    internal Hosts Hosts => Delivery.Hosts;
    internal BillingDelegationClock CheckoutClock { get; } = checkout;

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    internal static async Task<SimulatorPurchaseFixture> StartAsync(LicensingPostgreSqlFixture database, BillingDelegationClock checkout,
        IReadOnlyDictionary<string, string?>? settings = null, Action<IServiceCollection>? services = null, bool browser = false,
        IReadOnlyDictionary<string, string?>? merchantExtras = null, Action<IServiceCollection>? merchantServices = null,
        HttpMessageHandler? razorpayHandler = null, bool observeDelegation = false)
#pragma warning restore IB1004
    {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
        var delivery = await EntitlementDeliveryFixture.StartAsync(
            database,
            browser,
            settings ?? SimulatorSettings,
            licensingServices: services,
            prepareProvider: true,
            businessClock: checkout,
            merchantExtras: merchantExtras,
            merchantServices: merchantServices,
            checkoutClock: checkout,
            razorpayHandler: razorpayHandler,
            observeDelegation: observeDelegation);
#pragma warning restore CA2000
        if (!delivery.Trial.HasPreappliedCheckoutGrants)
        {
            await LicensingPostgreSqlFixture.ExecuteAsync(delivery.Hosts.LicensingOwner, RuntimeGrant);
        }

        return new(delivery, checkout);
    }

    /// <summary>One billing owner, <paramref name="count"/> really affiliated shops and an accepted monthly quote.</summary>
    internal async Task<Purchase> AcceptedQuoteAsync(int count = 3, string[]? names = null,
        long monthlyPricePaise = 12000L)
    {
        var payer = await SignInAsync(Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(payer.Client);
        var shops = new List<Merchant> { payer };
        for (var index = 1; index < count; index++)
        {
            shops.Add(await SignInAsync(Hosts, ShopRole.Owner));
        }

        if (names is not null)
        {
            await NameFixtureShopsAsync(shops, names);
        }

        foreach (var shop in shops)
        {
            await EntitlementDeliveryFixture.LinkAsync(account, payer, shop);
        }

        await Delivery.DrainAsync(source: true);
        await Delivery.DrainAsync(source: false);
        var plan = await CheckoutQuoteTests.PublishPlanAsync(Trial, monthlyPricePaise: monthlyPricePaise);
        var ids = shops.Select(shop => shop.ShopId).ToArray();
        var quote = await CheckoutQuoteTests.CreateQuoteAsync(payer.Client, account,
            new(Guid.NewGuid(), plan, "Month", ids, Math.Max(0, count - 3), 1));
        using var accepted = await payer.Client.PostAsJsonAsync(CheckoutQuoteTests.AcceptPath(quote), CheckoutQuoteTests.Accept(quote));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        return new(payer, account, [.. shops], (await accepted.Content.ReadFromJsonAsync<CheckoutQuoteV1>())!);
    }

    private async Task NameFixtureShopsAsync(List<Merchant> shops, string[] names)
    {
        Assert.Equal(shops.Count, names.Length);
        await using var connection = new NpgsqlConnection(Delivery.MerchantDb.ConnectionString);
        await connection.OpenAsync();
        foreach (var (shop, name) in shops.Zip(names))
        {
            await using var update = new NpgsqlCommand("UPDATE public.shops SET name = $1 WHERE id = $2", connection);
            update.Parameters.AddWithValue(name);
            update.Parameters.AddWithValue(shop.ShopId);
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }
    }

    internal static string PaymentPath(
        CheckoutQuoteV1 quote) => $"{CheckoutQuoteTests.OrdersPath(quote.AccountId)}/{quote.OrderId:D}/payment";
    internal static string AttemptsPath(CheckoutQuoteV1 quote) => $"{PaymentPath(quote)}/attempts";
    internal static string VerifyPath(CheckoutQuoteV1 quote, Guid attempt) => $"{AttemptsPath(quote)}/{attempt:D}/verify";
    internal static string CapturePath(CheckoutQuoteV1 quote, Guid attempt) => $"{AttemptsPath(quote)}/{attempt:D}/simulator/capture";

    internal static object Start(CheckoutQuoteV1 quote, Guid? key = null) =>
        new { operationKey = key ?? Guid.NewGuid(), expectedRevision = quote.Revision, snapshotHash = quote.SnapshotHash };

    internal static async Task<JsonElement> StartAsync(HttpClient client, CheckoutQuoteV1 quote, HttpStatusCode expected,
        Guid? key = null)
    {
        using var response = await client.PostAsJsonAsync(AttemptsPath(quote), Start(quote, key));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"{(int)response.StatusCode}: {body}");
        Assert.True(response.Headers.CacheControl?.NoStore);
        return JsonElement.Parse(body);
    }

    internal static Task<JsonElement> CaptureAsync(HttpClient client, CheckoutQuoteV1 quote, Guid attempt) =>
        PostAsync(client, CapturePath(quote, attempt), new { outcome = "Captured" });

    internal static Task<JsonElement> VerifyAsync(HttpClient client, CheckoutQuoteV1 quote, Guid attempt,
        string? launcherOutcome = null) =>
        PostAsync(client, VerifyPath(quote, attempt), new { launcherOutcome });

    internal static async Task<JsonElement> StatusAsync(HttpClient client, CheckoutQuoteV1 quote)
    {
        using var response = await client.GetAsync(new Uri(PaymentPath(quote), UriKind.Relative));
        Assert.True(response.Headers.CacheControl?.NoStore);
        return await ReadAsync(response);
    }

    internal static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        using var response = await client.PostAsJsonAsync(path, body);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return await ReadAsync(response);
    }

    internal async Task<long> CountAsync(string table, string where = "true") =>
        (long)(await LicensingPostgreSqlFixture.ReadScalarAsync(Hosts.LicensingOwner,
            $"SELECT count(*) FROM public.{table} WHERE {where}"))!;

    internal static void AssertStatus(JsonElement status, string payment, string fulfilment, string access)
    {
        Assert.Equal(payment, status.GetProperty("payment").GetString());
        Assert.Equal(fulfilment, status.GetProperty("fulfilment").GetString());
        Assert.Equal(access, status.GetProperty("access").GetString());
    }

    public ValueTask DisposeAsync() => Delivery.DisposeAsync();

    internal sealed record Purchase(Merchant Payer, Guid Account, Merchant[] Shops, CheckoutQuoteV1 Quote);
}
