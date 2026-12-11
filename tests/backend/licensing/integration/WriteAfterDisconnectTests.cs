using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Licensing.Application.Documents;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.Refunds;
using Intelibill.Shared.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using static Intelibill.Licensing.Integration.Tests.AccessStatusFixture;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// A caller that disconnects once a durable write has started. A merchant-delegated write passes the request's own
/// token, so the dropped request cancels its write and the transaction keeps nothing: the same operation key then
/// writes afresh. An invoice upload passes no token, so the dropped upload still commits and its key replays.
/// </summary>
public sealed class WriteAfterDisconnectTests(LicensingPostgreSqlFixture database) : IClassFixture<LicensingPostgreSqlFixture>
{
    [Fact]
    public async Task A_dropped_checkout_creation_keeps_no_order_and_its_key_creates_one_afterwards()
    {
        var cut = new DisconnectDuringWrite();
        await using var fixture = await StartAsync(services => cut.Install<ICheckoutOrderStore>(services,
            nameof(ICheckoutOrderStore.SaveAsync)));
        var payer = await SignInAsync(fixture.Hosts, ShopRole.Owner);
        var account = await CreateAccountAsync(payer.Client);
        await EntitlementDeliveryFixture.LinkAsync(account, payer, payer);
        await fixture.Delivery.DrainAsync(source: true);
        await fixture.Delivery.DrainAsync(source: false);
        var plan = await CheckoutQuoteTests.PublishPlanAsync(fixture.Trial);
        var orders = CheckoutQuoteTests.OrdersPath(account);
        var create = new CreateCheckoutQuoteV1(Guid.NewGuid(), plan, "Month", [payer.ShopId], 0, 1);

        cut.Arm();
        using (await payer.Client.PostAsJsonAsync(orders, create))
        {
            Assert.Equal(1, cut.Disconnects);
        }

        await cut.WriteSettledAsync();
        Assert.Equal(0L, await fixture.CountAsync("checkout_orders"));

        using var retried = await payer.Client.PostAsJsonAsync(orders, create);
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.Equal(1L, await fixture.CountAsync("checkout_orders"));
    }

    [Fact]
    public async Task A_dropped_refund_request_keeps_no_request_and_its_key_records_one_afterwards()
    {
        var cut = new DisconnectDuringWrite();
        await using var fixture = await StartAsync(services => cut.Install<IRefundRequestStore>(services,
            nameof(IRefundRequestStore.SaveAsync)));
        var purchase = await PaymentConfirmationTests.VerifiedAsync(fixture);
        var client = purchase.Payer.Client;
        var confirmation = await RefundRequestTests.ConfirmationIdAsync(client, purchase.Account, purchase.Quote.OrderId);
        var body = RefundRequestTests.RequestBody(purchase.Quote.OrderId, confirmation, 4500L, "Duplicate shop setup before go-live");

        cut.Arm();
        using (await RefundRequestTests.PostRefundAsync(client, purchase.Account, body))
        {
            Assert.Equal(1, cut.Disconnects);
        }

        await cut.WriteSettledAsync();
        Assert.Equal(0L, await fixture.CountAsync("refund_requests"));

        using var retried = await RefundRequestTests.PostRefundAsync(client, purchase.Account, body);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal(1L, await fixture.CountAsync("refund_requests"));
        // A replay returns 200 too; a second store write proves this retry created the request.
        Assert.Equal(2, cut.WriteCalls);
    }

    [Fact]
    public async Task A_dropped_invoice_upload_still_commits_and_its_key_replays()
    {
        var cut = new DisconnectDuringWrite();
        await using var fixture = await StartAsync(services => cut.Install<IBillingDocumentStore>(services,
            nameof(IBillingDocumentStore.InsertAsync)));
        var purchase = await PaymentConfirmationTests.VerifiedAsync(fixture);
        using var billing = await InvoiceAttachmentTests.SignInBillingAsync(fixture);
        var path = InvoiceAttachmentTests.Path(purchase.Quote);
        var bytes = InvoiceAttachmentTests.Pdf();
        var metadata = InvoiceAttachmentTests.Metadata(bytes);
        using var previewed = await ComplimentaryGrantFixture.PostAsync(billing, path + "/preview", metadata);
        var digest = (await previewed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("previewDigest").GetString()!;
        var key = Guid.NewGuid();
        var command = InvoiceCorrectionTests.SupersedeCommand(metadata, digest, key);

        cut.Arm();
        await Assert.ThrowsAnyAsync<Exception>(() => UploadAsync(billing, path, command, bytes));
        Assert.Equal(1, cut.Disconnects);
        await cut.WriteSettledAsync();
        Assert.True(await CommittedAsync(fixture, "billing_document_versions"), "The dropped upload was not committed.");

        using var recovered = await billing.SendAsync(HttpMethod.Get, $"{path}/operations/{key:D}");
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        using var replay = await UploadAsync(billing, path, command, bytes);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(1L, await fixture.CountAsync("billing_document_versions"));
    }

    /// <summary>The write ran after the caller left, so its transaction commits on the server's own time.</summary>
    private static async Task<bool> CommittedAsync(SimulatorPurchaseFixture fixture, string table)
    {
        for (var attempt = 0; attempt < 150; attempt++)
        {
            if (await fixture.CountAsync(table) == 1L)
            {
                return true;
            }

            await Task.Delay(100);
        }
        return false;
    }

    private Task<SimulatorPurchaseFixture> StartAsync(Action<IServiceCollection> services) =>
        SimulatorPurchaseFixture.StartAsync(database, new BillingDelegationClock { Now = InvoiceAttachmentTests.Instant },
            ManualPaymentTests.Settings, services);

    private static async Task<HttpResponseMessage> UploadAsync(SessionRefreshCookieBrowser billing, string path,
        object command, byte[] bytes)
    {
        using var form = new MultipartFormDataContent();
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        form.Add(JsonContent.Create(command), "command");
#pragma warning restore CA2000
#pragma warning disable CA2000 // The request payload must remain available until the send completes.
        var content = new ByteArrayContent(bytes);
#pragma warning restore CA2000
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(content, "content", "fixture-invoice.pdf");
        return await billing.SendAsync(HttpMethod.Post, path, form, await CatalogueAdminFixture.ProofAsync(billing));
    }
}
