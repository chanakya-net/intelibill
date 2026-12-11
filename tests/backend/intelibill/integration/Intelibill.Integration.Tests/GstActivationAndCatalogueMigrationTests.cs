using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed partial class GstActivationAndCatalogueMigrationTests(PostgreSqlTestFixture fixture, ITestOutputHelper output)
    : OfflinePermitHttpFixture(fixture, output)
{
    private const string ValidKarnatakaGstin = "29AAPFU0939F1ZR";

    [Fact]
    public async Task Pr5_StaleRevision_CommittedReplay_AndSeriesClaimRules()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var start = At("2027-01-20T10:00:00Z");
        var actor = await OpenShopAsync(client, start, start.AddDays(30), goods: false, licensed: false);

        var (itemId, batchId, barcode) = await SeedPricedGoodAsync(client, "Basmati Rice 1kg", 100m, null, 0m);

        using var previewRes = await PreviewUnregisteredSaleAsync(client, batchId, barcode);
        var preview = await ReadSuccessAsync(previewRes);
        var initialRevision = preview.GetProperty("taxProfileRevision").GetInt32();
        Assert.True(initialRevision >= 0);
        Assert.Equal("NoGst", preview.GetProperty("salesGstMode").GetString());

        // Legacy client omits expectedTaxProfileRevision on non-converted shop -> succeeds and consumes series A.
        var replayKey = $"legacy-replay-{Guid.NewGuid():N}";
        var saleItem = new
        {
            inventoryBatchId = batchId,
            barcode,
            batchNumber = "LOT-1",
            itemName = "Basmati Rice 1kg",
            quantity = 1m,
            costPrice = 50m,
            salesPrice = 100m,
            mrp = 100m,
            taxRatePercent = 0m,
            isPriceIncludingTax = true,
            itemDiscount = new { type = 0, value = 0m },
            clientLineKey = "line-1",
            lineType = "Goods",
        };
        var legacyPayload = new
        {
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 100m,
            dueAmount = 0m,
            idempotencyKey = replayKey,
            saleDiscount = new { type = 0, value = 0m },
            items = new[] { saleItem },
        };
        using var firstSaleRes = await client.PostAsJsonAsync("/api/sales", legacyPayload, Ct);
        var firstSale = await ReadSuccessAsync(firstSaleRes);
        var firstInvoice = firstSale.GetProperty("invoiceNumber").GetString()!;
        Assert.StartsWith("A/", firstInvoice, StringComparison.Ordinal);

        using var conflictPut = await TryActivateClaimedSeriesAsync(client, actor);
        await AssertProblemAsync(conflictPut, HttpStatusCode.Conflict, "Invoice.SeriesRegistrationChanged");

        using var activatePut = await ActivateUnclaimedSeriesAsync(client, actor);
        await VerifyActivatedShopAsync(actor, initialRevision, activatePut);

        using var filingGet = await client.GetAsync($"/api/shops/{actor.Shop}/gst-filing-profile", Ct);
        var filing = await ReadSuccessAsync(filingGet);
        Assert.Equal("2027-01-10", filing.GetProperty("registrationDate").GetString());

        using var staleSaleRes = await SubmitStaleCartAsync(client, initialRevision, saleItem);
        await AssertProblemAsync(staleSaleRes, HttpStatusCode.Conflict, "Sale.TaxProfileChanged");

        using var missingRevRes = await SubmitCartWithoutRevisionAsync(client, saleItem);
        await VerifyMissingRevisionConflictAsync(actor, batchId, missingRevRes);

        // Replaying the committed pre-change checkout returns the original unregistered receipt intact.
        using var replayRes = await client.PostAsJsonAsync("/api/sales", legacyPayload, Ct);
        var replayed = await ReadSuccessAsync(replayRes);
        Assert.Equal(firstInvoice, replayed.GetProperty("invoiceNumber").GetString());
        Assert.Equal(firstSale.GetProperty("saleId").GetGuid(), replayed.GetProperty("saleId").GetGuid());

        await VerifyParallelBranchActivationAsync(host, start, itemId);
    }

    private static async Task<HttpResponseMessage> SubmitCartWithoutRevisionAsync<T>(HttpClient client, T saleItem)
    {
        // Legacy client omitting revision on a converted shop is also fenced with Sale.TaxProfileChanged.
        var missingRevRes = await client.PostAsJsonAsync("/api/sales", new
        {
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 100m,
            dueAmount = 0m,
            idempotencyKey = $"missing-rev-{Guid.NewGuid():N}",
            saleDiscount = new { type = 0, value = 0m },
            items = new[] { saleItem },
        }, Ct);
        return missingRevRes;
    }

    private static async Task<HttpResponseMessage> SubmitStaleCartAsync<T>(HttpClient client, int initialRevision, T saleItem)
    {
        // Pre-change cart submitted with stale initialRevision fails with Sale.TaxProfileChanged and zero side effects.
        var staleSaleRes = await client.PostAsJsonAsync("/api/sales", new
        {
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 100m,
            dueAmount = 0m,
            expectedTaxProfileRevision = initialRevision,
            idempotencyKey = $"stale-{Guid.NewGuid():N}",
            saleDiscount = new { type = 0, value = 0m },
            items = new[] { saleItem },
        }, Ct);
        return staleSaleRes;
    }

    private static async Task<HttpResponseMessage> PreviewUnregisteredSaleAsync(
        HttpClient client,
        Guid batchId,
        string barcode)
    {
        // Preview at initial revision returns Unregistered mode and taxProfileRevision.
        var previewRes = await client.PostAsJsonAsync("/api/sales/preview", new
        {
            saleDiscount = new { type = 0, value = 0m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batchId,
                    barcode,
                    batchNumber = "LOT-1",
                    itemName = "Basmati Rice 1kg",
                    quantity = 1m,
                    costPrice = 50m,
                    salesPrice = 100m,
                    mrp = 100m,
                    taxRatePercent = 0m,
                    isPriceIncludingTax = true,
                    itemDiscount = new { type = 0, value = 0m },
                    clientLineKey = "line-1",
                    lineType = "Goods",
                },
            },
        }, Ct);
        return previewRes;
    }

    private static async Task<HttpResponseMessage> RequestRegularGstActivationAsync(HttpClient client, Actor actor)
    {
        // Activate Regular GST -> existing sellables require GST review.
        var activatePut = await client.PutAsJsonAsync($"/api/shops/{actor.Shop}/tax-profile", new
        {
            legalName = "Approval Test Mart",
            gstNumber = ValidKarnatakaGstin,
            stateCode = "29",
            taxRegime = "Regular",
            invoiceSeriesCode = "G",
            eInvoiceStatus = "BelowThreshold",
        }, Ct);
        return activatePut;
    }

    private static async Task<HttpResponseMessage> TryActivateClaimedSeriesAsync(HttpClient client, Actor actor)
    {
        // Reusing series A for Regular GST activation is refused with zero partial update.
        var conflictPut = await client.PutAsJsonAsync($"/api/shops/{actor.Shop}/tax-profile", new
        {
            legalName = "Migration Test Traders",
            gstNumber = ValidKarnatakaGstin,
            stateCode = "29",
            taxRegime = "Regular",
            invoiceSeriesCode = "A",
            eInvoiceStatus = "BelowThreshold",
        }, Ct);
        return conflictPut;
    }

    private static async Task<HttpResponseMessage> ActivateUnclaimedSeriesAsync(HttpClient client, Actor actor)
    {
        // Activate Regular GST with free series G and a valid statutory registration date.
        var regDate = new DateOnly(2027, 1, 10);
        var activatePut = await client.PutAsJsonAsync($"/api/shops/{actor.Shop}/tax-profile", new
        {
            legalName = "Migration Test Traders",
            gstNumber = ValidKarnatakaGstin,
            stateCode = "29",
            taxRegime = "Regular",
            invoiceSeriesCode = "G",
            eInvoiceStatus = "BelowThreshold",
            gstRegistrationDate = regDate,
        }, Ct);
        return activatePut;
    }

    private async Task VerifyActivatedShopAsync(Actor actor, int initialRevision, HttpResponseMessage activatePut)
    {
        var activatedShop = await ReadSuccessAsync(activatePut);
        var activatedRevision = activatedShop.GetProperty("taxProfileRevision").GetInt32();
        Assert.Equal(initialRevision + 1, activatedRevision);
        Assert.Equal(activatedRevision, activatedShop.GetProperty("gstConversionRevision").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, activatedShop.GetProperty("taxProfileActivatedAt").ValueKind);

        // Claimed series G exists at NextNumber = 1 (zero invoice numbers consumed) and filing profile has regDate.
        await using (var db = Open(Migrator))
        {
            var seqG = await db.InvoiceSequences.SingleAsync(s => s.ShopId == actor.Shop && s.SeriesCode == "G", Ct);
            Assert.Equal(1, seqG.NextNumber);
        }
    }

    private async Task VerifyMissingRevisionConflictAsync(
        Actor actor,
        Guid batchId,
        HttpResponseMessage missingRevRes)
    {
        await AssertProblemAsync(missingRevRes, HttpStatusCode.Conflict, "Sale.TaxProfileChanged");

        await using (var db = Open(Migrator))
        {
            Assert.Equal(1, await db.Sales.CountAsync(s => s.ShopId == actor.Shop, Ct));
            var seqG = await db.InvoiceSequences.SingleAsync(s => s.ShopId == actor.Shop && s.SeriesCode == "G", Ct);
            Assert.Equal(1, seqG.NextNumber);
            var batch = await db.InventoryBatches.SingleAsync(b => b.Id == batchId, Ct);
            Assert.Equal(9m, batch.Quantity);
        }
    }

    private async Task VerifyParallelBranchActivationAsync(
        ApiWebApplicationFactory host,
        DateTimeOffset start,
        Guid itemId)
    {
        // A second branch under the same GSTIN cannot claim series G.
        using var branchClient = CreateClient(host);
        var branch = await OpenShopAsync(branchClient, start, start.AddDays(30), goods: false, licensed: false);
        using var branchClaim = await branchClient.PutAsJsonAsync($"/api/shops/{branch.Shop}/tax-profile", new
        {
            legalName = "Migration Test Branch 2",
            gstNumber = ValidKarnatakaGstin,
            stateCode = "29",
            taxRegime = "Regular",
            invoiceSeriesCode = "G",
            eInvoiceStatus = "BelowThreshold",
        }, Ct);
        await AssertProblemAsync(branchClaim, HttpStatusCode.Conflict, "Invoice.SeriesRegisteredToAnotherShop");
        _ = itemId;
    }

    [Fact]
    public async Task Pr6_OfflineCutoverDrain_ControlledClock_AndLateReceiptSync()
    {
        var start = At("2027-01-20T12:00:00Z");
        var end = start.AddHours(1);
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var actor = await OpenHistoricalShopAsync(client, start, end);

        // Issue an offline receipt under the old unregistered lease before cutover.
        var preExpiryReceipt = await BuildIssuedInvoiceAsync(client, actor, start, end, "valid");

        // Offline cutover status reports active lease authority and earliestActivationAt.
        using var statusRes = await client.GetAsync($"/api/shops/{actor.Shop}/tax-profile/offline-cutover", Ct);
        var status = await ReadSuccessAsync(statusRes);
        Assert.False(status.GetProperty("draining").GetBoolean());
        Assert.False(status.GetProperty("canActivate").GetBoolean());
        var earliestActivationAt = status.GetProperty("earliestActivationAt").GetDateTimeOffset();

        // Direct activation while old lease can still issue is blocked.
        using var blockedPut = await client.PutAsJsonAsync($"/api/shops/{actor.Shop}/tax-profile", new
        {
            legalName = "Cutover Shop",
            gstNumber = ValidKarnatakaGstin,
            stateCode = "29",
            taxRegime = "Regular",
            invoiceSeriesCode = "G",
            eInvoiceStatus = "BelowThreshold",
        }, Ct);
        await AssertProblemAsync(blockedPut, HttpStatusCode.Conflict, "TaxProfile.ActiveOfflineLeasesRemain");

        // Start drain -> blocks new lease reservation.
        using var startDrainRes = await client.PostAsync($"/api/shops/{actor.Shop}/tax-profile/offline-cutover", null, Ct);
        var draining = await ReadSuccessAsync(startDrainRes);
        Assert.True(draining.GetProperty("draining").GetBoolean());

        using var fencedLeaseRes = await client.PostAsJsonAsync(
            "/api/sales/invoice-leases/reserve",
            new { deviceId = "second-device" },
            Ct);
        await AssertProblemAsync(fencedLeaseRes, HttpStatusCode.Conflict, "TaxProfile.OfflineCutoverDraining");

        // Cancel drain and restart safely (idempotent).
        using var cancelDrainRes = await client.DeleteAsync($"/api/shops/{actor.Shop}/tax-profile/offline-cutover", Ct);
        Assert.False((await ReadSuccessAsync(cancelDrainRes)).GetProperty("draining").GetBoolean());
        using var restartDrainRes = await client.PostAsync($"/api/shops/{actor.Shop}/tax-profile/offline-cutover", null, Ct);
        Assert.True((await ReadSuccessAsync(restartDrainRes)).GetProperty("draining").GetBoolean());

        // Advance controlled clock past lease expiry, then refresh verified licence projection at the new clock instant.
        _clock.Now = earliestActivationAt.AddMinutes(5);
        await ApplyAsync(actor.Binding, earliestActivationAt.AddDays(5), revision: 2);

        // Future statutory registration date fails with zero partial mutation.
        using var futureDatePut = await client.PutAsJsonAsync($"/api/shops/{actor.Shop}/tax-profile", new
        {
            legalName = "Cutover Shop",
            gstNumber = ValidKarnatakaGstin,
            stateCode = "29",
            taxRegime = "Regular",
            invoiceSeriesCode = "G",
            eInvoiceStatus = "BelowThreshold",
            gstRegistrationDate = new DateOnly(2028, 12, 31),
        }, Ct);
        await AssertProblemAsync(futureDatePut, HttpStatusCode.BadRequest, "GstFilingProfile.RegistrationDateInFuture");

        await VerifyCatalogueCutoverAsync(client, actor, preExpiryReceipt);
    }

    private async Task VerifyCatalogueCutoverAsync(
        HttpClient client,
        Actor actor,
        System.Text.Json.Nodes.JsonNode preExpiryReceipt)
    {
        // Now activate Regular GST atomically; stale cancel afterwards cannot undo activation.
        using var activatePut = await client.PutAsJsonAsync($"/api/shops/{actor.Shop}/tax-profile", new
        {
            legalName = "Cutover Shop",
            gstNumber = ValidKarnatakaGstin,
            stateCode = "29",
            taxRegime = "Regular",
            invoiceSeriesCode = "G",
            eInvoiceStatus = "BelowThreshold",
            gstRegistrationDate = new DateOnly(2027, 1, 15),
        }, Ct);
        var activated = await ReadSuccessAsync(activatePut);
        Assert.Equal("Regular", activated.GetProperty("taxProfile").GetProperty("taxRegime").GetString());
        Assert.True(activated.GetProperty("taxProfileRevision").GetInt32() >= 1);

        using var staleCancelRes = await client.DeleteAsync($"/api/shops/{actor.Shop}/tax-profile/offline-cutover", Ct);
        var afterStaleCancel = await ReadSuccessAsync(staleCancelRes);
        Assert.False(afterStaleCancel.GetProperty("draining").GetBoolean());
        Assert.True(afterStaleCancel.GetProperty("canActivate").GetBoolean());

        // Genuine pre-expiry receipt arriving after lease expiry enters historical-lease reconciliation,
        // and owner approval via RetryHistoricalLease posts it with its original A/... unregistered receipt.
        var syncResult = await SyncInvoiceAsync(client, preExpiryReceipt);
        Assert.Equal("NeedsReview", syncResult.GetProperty("status").GetString());
        Assert.Equal(
            "OfflineReconciliation.HistoricalLeaseReviewRequired",
            syncResult.GetProperty("errors")[0].GetProperty("code").GetString());
        var caseId = syncResult.GetProperty("reviewCaseId").GetGuid();
        var caseDetail = await GetCaseDetailAsync(client, caseId);
        using var resolveRes = await client.PostAsJsonAsync($"/api/offline-reconciliation/{caseId}/resolve", new
        {
            operationId = Guid.NewGuid().ToString("N"),
            expectedVersion = caseDetail.GetProperty("version").GetUInt32(),
            action = "RetryHistoricalLease",
            reason = "Genuine receipt issued before GST cutover lease expiry",
        }, Ct);
        await ReadSuccessAsync(resolveRes);
        await using var db = Open(Migrator);
        var syncedSale = await db.Sales.SingleAsync(s => s.ShopId == actor.Shop, Ct);
        Assert.StartsWith("A/", syncedSale.InvoiceNumber, StringComparison.Ordinal);
        Assert.Equal(0m, syncedSale.TotalTaxAmount);
        Assert.False(await db.GstOutwardLines.AnyAsync(l => l.SaleId == syncedSale.Id, Ct));
    }

    private static async Task<(Guid ItemId, Guid BatchId, string Barcode)> SeedPricedGoodAsync(
        HttpClient client,
        string name,
        decimal salesPrice,
        string? hsnCode,
        decimal taxRatePercent)
    {
        var barcode = Guid.NewGuid().ToString("N")[..12];
        using var response = await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = name,
            barcode,
            uom = "pcs",
            hsnCode,
            batchNumber = "LOT-1",
            quantity = 10m,
            totalPurchaseCost = salesPrice * 5m,
            mrp = salesPrice,
            salesPrice,
            taxRatePercent,
            taxIncluded = true,
            purchaseTaxIncluded = false,
        }, Ct);
        var body = await ReadSuccessAsync(response);
        return (body.GetProperty("itemId").GetGuid(), body.GetProperty("inventoryBatchId").GetGuid(), barcode);
    }
}
