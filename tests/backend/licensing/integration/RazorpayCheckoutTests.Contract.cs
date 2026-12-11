using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;
using static Intelibill.Licensing.Integration.Tests.SimulatorPurchaseFixture;
using static Intelibill.Licensing.Integration.Tests.RazorpayCheckoutTests;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>The same neutral adapter expectations, run against the simulator and the Razorpay fixture transport.</summary>
public sealed partial class RazorpayCheckoutTestsProviderContract(LicensingPostgreSqlFixture database)
    : IClassFixture<LicensingPostgreSqlFixture>
{
    public static TheoryData<string> Providers => [with(Array.Empty<string>()), "simulator", "razorpay"];

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ContractCapturedFullPaymentFulfilsOnceAcrossReplayAndRaces(string provider)
    {
        await using var run = await ContractRun.StartAsync(database, provider);
        await run.CaptureAsync();

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => run.VerifyAsync(null, null)));
        AssertStatus(await run.VerifyAsync("Success", null), "Verified", "Fulfilled", "Applying");
        await SimulatorPurchaseTests.AssertSingleFulfilmentAsync(run.Fixture, run.Quote, 1);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ContractCancellationAndMalformedProofGrantNothing(string provider)
    {
        await using var run = await ContractRun.StartAsync(database, provider);
        var malformed = new Dictionary<string, string> { ["razorpay_signature"] = "not-a-signature" };

        AssertStatus(await run.VerifyAsync("Cancelled", null), "PendingVerification", "NotFulfilled", "NotApplicable");
        AssertStatus(await run.VerifyAsync("Success", malformed), "PendingVerification", "NotFulfilled", "NotApplicable");
        Assert.Equal(0L, await run.Fixture.CountAsync("verified_payments"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ContractPendingCaptureGrantsNothingUntilTheFullCaptureIsObserved(string provider)
    {
        await using var run = await ContractRun.StartAsync(database, provider);
        await run.PendAsync();

        AssertStatus(await run.VerifyAsync("Success", null), "PendingVerification", "NotFulfilled", "NotApplicable");
        Assert.Equal(0L, await run.Fixture.CountAsync("verified_payments"));
        Assert.Equal(0L, await run.Fixture.CountAsync("payment_fulfilments"));

        await run.CaptureAsync();
        AssertStatus(await run.VerifyAsync(null, null), "Verified", "Fulfilled", "Applying");
        await SimulatorPurchaseTests.AssertSingleFulfilmentAsync(run.Fixture, run.Quote, 1);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ContractWrongAmountCaptureGrantsNothing(string provider)
    {
        await using var run = await ContractRun.StartAsync(database, provider);
        await run.CaptureWrongAmountAsync();

        Assert.NotEqual("Fulfilled", (await run.VerifyAsync(null, null)).GetProperty("fulfilment").GetString());
        Assert.Equal(0L, await run.Fixture.CountAsync("verified_payments"));
        Assert.Equal(0L, await run.Fixture.CountAsync("payment_fulfilments"));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ContractUnsupportedConfigurationRefusesCheckout(string provider)
    {
        var settings = provider == "razorpay" ? FakeRazorpay.Settings() : new Dictionary<string, string?> { ["Payments:Mode"] = "Off" };
        if (provider == "razorpay")
        {
            settings["Payments:Razorpay:AllowPartialPayment"] = "true";
        }

        using var fake = new FakeRazorpay();
        await using var fixture = await SimulatorPurchaseFixture.StartAsync(
            database,
            new BillingDelegationClock { Now = ShopTrialFixture.Start },
            settings,
            razorpayHandler: fake);
        var (payer, _, _, quote) = await fixture.AcceptedQuoteAsync(1);

        using var response = await payer.Client.PostAsJsonAsync(AttemptsPath(quote), Start(quote));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    private sealed class ContractRun : IAsyncDisposable
    {
        private readonly Rig? razorpay;
        private readonly SimulatorPurchaseFixture? simulator;

        private ContractRun(
            Rig? razorpay,
            SimulatorPurchaseFixture? simulator,
            Merchant payer,
            Intelibill.Shared.Contracts.V1.CheckoutQuoteV1 quote)
            => (this.razorpay, this.simulator, Payer, Quote) = (razorpay, simulator, payer, quote);

        internal Merchant Payer { get; }
        internal Guid Attempt { get; private set; }
        internal FakeRazorpay? Fake => razorpay?.Fake;
        internal string? CapturedPayment { get; private set; }
        internal Intelibill.Shared.Contracts.V1.CheckoutQuoteV1 Quote { get; }
        internal SimulatorPurchaseFixture Fixture => razorpay?.Fixture ?? simulator!;

        internal static async Task<ContractRun> StartAsync(LicensingPostgreSqlFixture database, string provider)
        {
            ContractRun run;
            if (provider == "razorpay")
            {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
                var rig = await Rig.StartAsync(database);
#pragma warning restore CA2000
                run = new(rig, null, rig.Payer, rig.Quote);
            }
            else
            {
#pragma warning disable CA2000 // Keep the resource available for the full test fixture lifetime.
                var fixture = await SimulatorPurchaseFixture.StartAsync(
                    database,
                    new BillingDelegationClock { Now = ShopTrialFixture.Start });
#pragma warning restore CA2000
                var (payer, _, _, quote) = await fixture.AcceptedQuoteAsync(1);
                run = new(null, fixture, payer, quote);
            }
            run.Attempt = (await SimulatorPurchaseFixture.StartAsync(
                run.Payer.Client,
                run.Quote,
                HttpStatusCode.Created)).GetProperty("attemptId").GetGuid();
            return run;
        }

        internal async Task CaptureAsync()
        {
            if (razorpay is { } rig)
            {
                CapturedPayment = rig.Fake.AddPayment(rig.Fake.OrderId(), "captured");
            }
            else
            {
                await SimulatorPurchaseFixture.CaptureAsync(Payer.Client, Quote, Attempt);
            }
        }

        internal async Task PendAsync()
        {
            if (razorpay is { } rig)
            {
                rig.Fake.AddPayment(rig.Fake.OrderId(), "authorized");
            }
            else
            {
                await SimulatorPurchaseFixture.PostAsync(Payer.Client, CapturePath(Quote, Attempt), new { outcome = "Delayed" });
            }
        }

        internal async Task CaptureWrongAmountAsync()
        {
            if (razorpay is { } rig)
            {
                rig.Fake.AddPayment(rig.Fake.OrderId(), "captured", amount: Quote.AmountPaise - 1);
                return;
            }
            await LicensingPostgreSqlFixture.ExecuteAsync(simulator!.Hosts.LicensingOwner, """
                SELECT set_config('app.development_gateway', 'on', false);
                INSERT INTO public.development_gateway_payments (provider_payment_reference, provider_order_reference,
                    amount_paise, currency, state, captured_at)
                SELECT 'dev_pay_wrong_amount', provider_order_reference, amount_paise - 1, 'INR', 'Captured', now()
                FROM public.development_gateway_sessions;
                """);
        }

        internal async Task<System.Text.Json.JsonElement> VerifyAsync(string? outcome, Dictionary<string, string>? proof)
        {
            using var response = await Payer.Client.PostAsJsonAsync(
                VerifyPath(Quote, Attempt),
                new { launcherOutcome = outcome, launcherProof = proof });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return System.Text.Json.JsonElement.Parse(await response.Content.ReadAsStringAsync());
        }

        public ValueTask DisposeAsync() => Fixture.DisposeAsync();
    }
}
