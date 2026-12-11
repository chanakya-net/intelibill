using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErrorOr;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Services.GstCataloguePreparation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Intelibill.Integration.Tests;

public sealed partial class GstActivationAndCatalogueMigrationTests
{
    [Fact]
    public async Task Pr7_SingleSellableApproval_InclusivePrice_VersionCheck_AndCheckoutGate()
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var start = At("2027-01-20T10:00:00Z");
        var actor = await OpenShopAsync(client, start, start.AddDays(30), goods: false, licensed: false);

        var (good1Id, batch1Id, barcode1) = await SeedPricedGoodAsync(client, "Packaged Tea 250g", 100m, null, 0m);
        var (good2Id, batch2Id, _) = await SeedPricedGoodAsync(client, "Coffee Powder 250g", 100m, null, 0m);
        using var svcRes = await client.PostAsJsonAsync("/api/services", new
        {
            name = "Express Delivery",
            code = "DEL-01",
            price = 50m,
            taxRatePercent = 0m,
            taxIncluded = true,
            isActive = true,
            supplyClass = "Taxable",
        }, Ct);
        var serviceId = (await ReadSuccessAsync(svcRes)).GetProperty("serviceId").GetGuid();

        using var activatePut = await RequestRegularGstActivationAsync(client, actor);
        var activated = await ReadSuccessAsync(activatePut);
        var revision = activated.GetProperty("taxProfileRevision").GetInt32();

        // Pending list shows all 3 sellables.
        using var pendingRes = await client.GetAsync($"/api/shops/{actor.Shop}/gst-approval/pending", Ct);
        var pending = await ReadSuccessAsync(pendingRes);
        Assert.Equal(2, pending.GetProperty("pendingItemCount").GetInt32());
        Assert.Equal(1, pending.GetProperty("pendingServiceCount").GetInt32());

        using var gatedSaleRes = await SellUnapprovedGoodAsync(client, batch1Id, barcode1, revision);
        await AssertProblemAsync(gatedSaleRes, HttpStatusCode.Conflict, "Sale.GstReviewRequired");
        using var approveRes = await VerifyNoStockChangeAndApproveGoodAsync(client, actor, good1Id, batch1Id, revision, pending);
        var approved = await ReadSuccessAsync(approveRes);
        Assert.Equal("090240", approved.GetProperty("hsnCode").GetString());

        using var okSaleRes = await SellApprovedGoodAsync(client, batch1Id, barcode1, revision);
        var okSale = await ReadSuccessAsync(okSaleRes);
        Assert.StartsWith("G/", okSale.GetProperty("invoiceNumber").GetString()!, StringComparison.Ordinal);
        Assert.Equal(100m, okSale.GetProperty("totalAmount").GetDecimal());

        // Concurrent lot edit invalidates stale version check on Good 2 approval.
        var item2Pending = pending.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("itemId").GetGuid() == good2Id);
        var staleBatch2Version = item2Pending.GetProperty("lots")[0].GetProperty("version").GetUInt32();
        using var bumpPriceRes = await client.PutAsJsonAsync($"/api/inventory/batches/{batch2Id}/prices", new
        {
            salesPrice = 105m,
            mrp = 105m,
            taxRatePercent = 0m,
            taxIncluded = true,
            expectedVersion = staleBatch2Version,
        }, Ct);
        await ReadSuccessAsync(bumpPriceRes);

        using var staleApproveRes = await client.PostAsJsonAsync($"/api/shops/{actor.Shop}/gst-approval/items/{good2Id}", new
        {
            expectedActivationRevision = revision,
            expectedItemVersion = item2Pending.GetProperty("version").GetUInt32(),
            hsnCode = "090121",
            supplyClass = "Taxable",
            defaultTaxRatePercent = 5m,
            pricePolicy = "KeepSellingPrice",
            lotOverrides = new[]
            {
                new { batchId = batch2Id, expectedBatchVersion = staleBatch2Version, taxRatePercent = 5m },
            },
        }, Ct);
        await AssertProblemAsync(staleApproveRes, HttpStatusCode.Conflict, "GstApproval.SellableVersionConflict");

        await VerifyApprovalAfterUnrelatedEditAsync(client, good1Id, barcode1, serviceId, revision);
    }

    private static async Task<HttpResponseMessage> SellUnapprovedGoodAsync(
        HttpClient client,
        Guid batch1Id,
        string barcode1,
        int revision)
    {
        // Direct sale of unapproved good fails before numbering/stock with Sale.GstReviewRequired.
        var good1Line = new
        {
            inventoryBatchId = batch1Id,
            barcode = barcode1,
            batchNumber = "LOT-1",
            itemName = "Packaged Tea 250g",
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
        var gatedSaleRes = await client.PostAsJsonAsync("/api/sales", new
        {
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 100m,
            dueAmount = 0m,
            expectedTaxProfileRevision = revision,
            idempotencyKey = $"gated-{Guid.NewGuid():N}",
            saleDiscount = new { type = 0, value = 0m },
            items = new[] { good1Line },
        }, Ct);
        return gatedSaleRes;
    }

    private async Task<HttpResponseMessage> VerifyNoStockChangeAndApproveGoodAsync(
        HttpClient client,
        Actor actor,
        Guid good1Id,
        Guid batch1Id,
        int revision,
        JsonElement pending)
    {
        await using (var db = Open(Migrator))
        {
            Assert.Equal(0, await db.Sales.CountAsync(s => s.ShopId == actor.Shop, Ct));
            Assert.Equal(10m, (await db.InventoryBatches.SingleAsync(b => b.Id == batch1Id, Ct)).Quantity);
        }

        // Approve Good 1 with KeepSellingPrice (inclusive ₹100 at 5% GST, HSN 090240).
        var item1Pending = pending.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("itemId").GetGuid() == good1Id);
        var batch1Version = item1Pending.GetProperty("lots")[0].GetProperty("version").GetUInt32();
        var approveRes = await client.PostAsJsonAsync($"/api/shops/{actor.Shop}/gst-approval/items/{good1Id}", new
        {
            expectedActivationRevision = revision,
            expectedItemVersion = item1Pending.GetProperty("version").GetUInt32(),
            hsnCode = "090240",
            supplyClass = "Taxable",
            defaultTaxRatePercent = 5m,
            pricePolicy = "KeepSellingPrice",
            lotOverrides = new[]
            {
                new { batchId = batch1Id, expectedBatchVersion = batch1Version, taxRatePercent = 5m },
            },
        }, Ct);
        return approveRes;
    }

    private static async Task<HttpResponseMessage> SellApprovedGoodAsync(
        HttpClient client,
        Guid batch1Id,
        string barcode1,
        int revision)
    {
        // Good 1 can now issue a valid GST invoice at ₹100 total while Good 2 stays pending.
        var okSaleRes = await client.PostAsJsonAsync("/api/sales", new
        {
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 100m,
            dueAmount = 0m,
            expectedTaxProfileRevision = revision,
            idempotencyKey = $"ok-gst-{Guid.NewGuid():N}",
            saleDiscount = new { type = 0, value = 0m },
            items = new[]
            {
                new
                {
                    inventoryBatchId = batch1Id,
                    barcode = barcode1,
                    batchNumber = "LOT-1",
                    itemName = "Packaged Tea 250g",
                    quantity = 1m,
                    costPrice = 50m,
                    salesPrice = 100m,
                    mrp = 100m,
                    taxRatePercent = 5m,
                    isPriceIncludingTax = true,
                    hsnCode = "090240",
                    itemDiscount = new { type = 0, value = 0m },
                    clientLineKey = "line-1",
                    lineType = "Goods",
                },
            },
        }, Ct);
        return okSaleRes;
    }

    private async Task VerifyApprovalAfterUnrelatedEditAsync(
        HttpClient client,
        Guid good1Id,
        string barcode1,
        Guid serviceId,
        int revision)
    {
        // Unrelated edit on Good 1 retains approval; material HSN edit invalidates approval.
        using var renameRes = await client.PatchAsJsonAsync($"/api/items/{good1Id}", new
        {
            name = "Packaged Tea 250g Special",
            barcode = barcode1,
            uom = "pcs",
            hsnCode = "090240",
            supplyClass = "Taxable",
            defaultTaxRatePercent = 5m,
            defaultTaxIncluded = true,
        }, Ct);
        await ReadSuccessAsync(renameRes);
        await using (var db = Open(Migrator))
        {
            Assert.Equal(revision, (await db.Items.SingleAsync(i => i.Id == good1Id, Ct)).SalesGstApprovedRevision);
        }

        using var materialEditRes = await client.PatchAsJsonAsync($"/api/items/{good1Id}", new
        {
            name = "Packaged Tea 250g Special",
            barcode = barcode1,
            uom = "pcs",
            hsnCode = "090230",
            supplyClass = "Taxable",
            defaultTaxRatePercent = 5m,
            defaultTaxIncluded = true,
        }, Ct);
        await ReadSuccessAsync(materialEditRes);
        await using (var db = Open(Migrator))
        {
            Assert.Null((await db.Items.SingleAsync(i => i.Id == good1Id, Ct)).SalesGstApprovedRevision);
        }

        _ = serviceId;
    }

    [Fact]
    public async Task Pr8And9_FiveHundredSellableScan_CrossPagePreview_AndIdempotentBulkApply()
    {
        var fakeBarcodeLookup = new FakeNullAuthBarcodeLookup();
        using var host = CreateHost(configure: services =>
        {
            services.RemoveAll<IExternalProductLookupService>();
            services.RemoveAll<IExternalHsnLookupService>();
            services.AddSingleton<IExternalProductLookupService>(fakeBarcodeLookup);
            services.AddSingleton<IExternalHsnLookupService>(new FakeEmptyHsnLookup());
        });
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var start = At("2027-01-20T10:00:00Z");
        var actor = await OpenShopAsync(client, start, start.AddDays(30), goods: false, licensed: false);

        // Seed 500 active items directly in PostgreSQL: 460 ready (HSN 100630, 5%) + 40 missing HSN (exceptions).
        await using (var db = Open(Migrator))
        {
            var items = new List<Item>(500);
            var batches = new List<InventoryBatch>(500);
            for (var i = 0; i < 500; i++)
            {
                SeedCatalogueItem(actor, items, batches, i);
            }

            db.Items.AddRange(items);
            db.InventoryBatches.AddRange(batches);
            await db.SaveChangesAsync(Ct);
        }

        // Activate Regular GST -> all 500 pre-existing items require review.
        using var activatePut = await client.PutAsJsonAsync($"/api/shops/{actor.Shop}/tax-profile", new
        {
            legalName = "Bulk Migration Supermart",
            gstNumber = ValidKarnatakaGstin,
            stateCode = "29",
            taxRegime = "Regular",
            invoiceSeriesCode = "G",
            eInvoiceStatus = "BelowThreshold",
        }, Ct);
        var activatedBody = await ReadSuccessAsync(activatePut);
        var activationRevision = activatedBody.GetProperty("taxProfileRevision").GetInt32();

        // Owner starts a durable catalogue scan.
        using var startRes = await client.PostAsJsonAsync($"/api/shops/{actor.Shop}/gst-catalogue-preparation/scans", new { }, Ct);
        var scanId = await RunQueuedCatalogueScanAsync(host, startRes);

        using var pollRes = await client.GetAsync(
            $"/api/shops/{actor.Shop}/gst-catalogue-preparation/scans/{scanId}?status=ReadyToApply&page=1&pageSize=10", Ct);
        var scanResult = await ReadSuccessAsync(pollRes);

        var summary = scanResult.GetProperty("scan");
        Assert.Equal("Completed", summary.GetProperty("status").GetString());
        Assert.Equal(500, summary.GetProperty("totalCount").GetInt32());
        Assert.Equal(460, summary.GetProperty("readyCount").GetInt32());
        Assert.Equal(40, summary.GetProperty("needsReviewCount").GetInt32());

        var excludedIds = scanResult.GetProperty("rows").EnumerateArray().Take(2).Select(r => r.GetProperty("rowId").GetGuid()).ToArray();

        // Cross-page preview covers 458 ready rows (460 - 2 excluded).
        using var previewRes = await client.PostAsJsonAsync(
            $"/api/shops/{actor.Shop}/gst-catalogue-preparation/scans/{scanId}/preview-apply",
            new
            {
                activationRevision,
                selectionMode = "AllReady",
                excludedRowIds = excludedIds,
                pricePolicy = "KeepSellingPrice",
            },
            Ct);
        await VerifyBulkPreviewAndApprovalAsync(fakeBarcodeLookup, client, actor, activationRevision, scanId, previewRes);
    }

    private static void SeedCatalogueItem(
        Actor actor,
        List<Item> items,
        List<InventoryBatch> batches,
        int i)
    {
        var isReady = i < 460;
        var item = Item.Create(
            actor.Shop,
            $"Bulk Item {i:D3}",
            null,
            "pcs",
            $"BLK{i:D6}",
            true,
            actor.User,
            isReady ? "100630" : null,
            isReady ? 5m : 0m,
            true,
            null,
            GstSupplyClass.Taxable);
        items.Add(item);
        batches.Add(InventoryBatch.Create(
            actor.Shop,
            item.Id,
            $"LOT-{i:D3}",
            10m,
            60m,
            100m,
            100m,
            isReady ? 5m : 0m,
            true,
            null,
            null,
            null,
            actor.User,
            false).Value);
    }

    private static async Task<Guid> RunQueuedCatalogueScanAsync(
        ApiWebApplicationFactory host,
        HttpResponseMessage startRes)
    {
        var started = await ReadSuccessAsync(startRes);
        var scanId = started.GetProperty("scanId").GetGuid();

        // Claim and execute the queued scan deterministically via GstCatalogueScanClaimer + GstCatalogueScanRunner.
        await using (var claimScope = host.Services.CreateAsyncScope())
        {
            var claimer = claimScope.ServiceProvider.GetRequiredService<GstCatalogueScanClaimer>();
            var claim = await claimer.TryClaimNextAsync(Ct);
            Assert.NotNull(claim);
            Assert.Equal(scanId, claim.ScanId);

            await using var runScope = host.Services.CreateAsyncScope();
            var runner = runScope.ServiceProvider.GetRequiredService<GstCatalogueScanRunner>();
            await runner.RunAsync(claim, Ct);
        }
        return scanId;
    }

    private async Task VerifyBulkPreviewAndApprovalAsync(
        FakeNullAuthBarcodeLookup fakeBarcodeLookup,
        HttpClient client,
        Actor actor,
        int activationRevision,
        Guid scanId,
        HttpResponseMessage previewRes)
    {
        var bulkPreview = await ReadSuccessAsync(previewRes);
        Assert.Equal(458, bulkPreview.GetProperty("selectedCount").GetInt32());
        var selectedRows = bulkPreview.GetProperty("resolvedRows").EnumerateArray()
            .Select(r => new
            {
                rowId = r.GetProperty("rowId").GetGuid(),
                expectedRowVersion = r.GetProperty("expectedRowVersion").GetInt32(),
            })
            .ToArray();

        // Confirm bulk apply idempotently with KeepSellingPrice.
        var operationKey = $"bulk-{Guid.NewGuid():N}";
        var applyPayload = new
        {
            operationKey,
            activationRevision,
            pricePolicy = "KeepSellingPrice",
            rows = selectedRows,
        };
        using var applyRes = await client.PostAsJsonAsync(
            $"/api/shops/{actor.Shop}/gst-catalogue-preparation/scans/{scanId}/bulk-apply",
            applyPayload,
            Ct);
        var applied = await ReadSuccessAsync(applyRes);
        Assert.Equal("Completed", applied.GetProperty("status").GetString());
        Assert.Equal(458, applied.GetProperty("appliedCount").GetInt32());
        Assert.Equal(0, applied.GetProperty("staleCount").GetInt32());
        Assert.Equal(0, applied.GetProperty("failedCount").GetInt32());

        // Exact replay returns the same bulk-apply record without re-applying.
        using var replayApplyRes = await client.PostAsJsonAsync(
            $"/api/shops/{actor.Shop}/gst-catalogue-preparation/scans/{scanId}/bulk-apply",
            applyPayload,
            Ct);
        var replayedApply = await ReadSuccessAsync(replayApplyRes);
        Assert.Equal(applied.GetProperty("bulkApplyId").GetGuid(), replayedApply.GetProperty("bulkApplyId").GetGuid());
        Assert.Equal(458, replayedApply.GetProperty("appliedCount").GetInt32());

        // Same operationKey with a different payload is refused with 409.
        using var conflictingKeyRes = await client.PostAsJsonAsync(
            $"/api/shops/{actor.Shop}/gst-catalogue-preparation/scans/{scanId}/bulk-apply",
            new
            {
                operationKey,
                activationRevision,
                pricePolicy = "KeepSellingPrice",
                rows = selectedRows.Take(10).ToArray(),
            },
            Ct);
        await AssertProblemAsync(conflictingKeyRes, HttpStatusCode.Conflict, "GstCataloguePreparation.BulkApplyOperationConflict");

        // Worker used API-key-only (null Authorization) lookup on every barcode call.
        Assert.True(fakeBarcodeLookup.CallCount > 0);
        Assert.True(fakeBarcodeLookup.AllCallsOmittedAuthorization);

        // Verify PostgreSQL state: 458 approved, 42 still pending, ₹100 selling price / 10 qty / ₹60 cost untouched.
        await using (var db = Open(Migrator))
        {
            var approvedCount = await db.Items.CountAsync(
                i => i.ShopId == actor.Shop && i.SalesGstApprovedRevision == activationRevision,
                Ct);
            var pendingCount = await db.Items.CountAsync(i => i.ShopId == actor.Shop && i.SalesGstApprovedRevision == null, Ct);
            Assert.Equal(458, approvedCount);
            Assert.Equal(42, pendingCount);

            var sampleBatch = await db.InventoryBatches.FirstAsync(b => b.ShopId == actor.Shop, Ct);
            Assert.Equal(100m, sampleBatch.SalesPrice);
            Assert.Equal(10m, sampleBatch.Quantity);
            Assert.Equal(60m, sampleBatch.CostPrice);
        }
    }

    private sealed class FakeNullAuthBarcodeLookup : IExternalProductLookupService
    {
        public int CallCount { get; private set; }
        public bool AllCallsOmittedAuthorization { get; private set; } = true;

        public Task<ErrorOr<ExternalProductLookupResult?>> LookupByBarcodeAsync(
            string barcode,
            string? authorizationHeader,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            if (authorizationHeader is not null)
            {
                AllCallsOmittedAuthorization = false;
            }

            return Task.FromResult<ErrorOr<ExternalProductLookupResult?>>((ExternalProductLookupResult?)null);
        }
    }

    private sealed class FakeEmptyHsnLookup : IExternalHsnLookupService
    {
        public Task<ErrorOr<ApiResponse<IReadOnlyList<ExternalHsnSuggestion>>>> LookupAsync(
            string productName,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<ErrorOr<ApiResponse<IReadOnlyList<ExternalHsnSuggestion>>>>(
                new ApiResponse<IReadOnlyList<ExternalHsnSuggestion>>(true, [], null));
    }
}
