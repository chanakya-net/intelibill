using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Intelibill.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class SupplierBillRecordingTests
{
    [Fact]
    public async Task UnregisteredShop_RecordsSupplierGstAndSellsAtTheFinalRetailPrice()
    {
        var (client, supplier) = await CreateSut(new { stateCode = "29", taxRegime = "Unregistered" });
        using var scope = client;
        var barcode = $"B-{Guid.NewGuid():N}";
        var intake = await JsonAsync(await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = "Unregistered goods",
            barcode,
            hsnCode = "1006",
            uom = "PCS",
            batchNumber = "UNREG",
            quantity = 1,
            totalPurchaseCost = 118m,
            mrp = 200m,
            salesPrice = 150m,
            taxRatePercent = 18m,
            taxIncluded = true,
            purchaseTaxIncluded = true,
            supplierId = supplier,
        }));
        var batchId = intake.GetProperty("inventoryBatchId").GetGuid();
        var lots = await JsonAsync(await client.GetAsync($"/api/supplier-bills/unbilled-lots?supplierId={supplier}"));
        var lotId = Assert.Single(lots.EnumerateArray()).GetProperty("receiptValueId").GetGuid();

        var saved = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills",
            Bill(supplier, "UNREG-118", Guid.NewGuid(), lot: lotId, itcEligibility: "IneligibleOther")));
        var billId = saved.GetProperty("id").GetGuid();
        var bill = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{billId}"));
        Assert.Equal(118m, bill.GetProperty("documentTotal").GetDecimal());
        Assert.Equal(9m, bill.GetProperty("cgstTotal").GetDecimal());
        Assert.Equal(9m, bill.GetProperty("sgstUtgstTotal").GetDecimal());
        Assert.Equal(118m, await StoredCostAsync(batchId));

        var sale = await JsonAsync(await client.PostAsJsonAsync("/api/sales", new
        {
            idempotencyKey = Guid.NewGuid().ToString("N"),
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 150m,
            items = new[]
            {
                new
                {
                    barcode, batchNumber = "UNREG", itemName = "Unregistered goods", quantity = 1m,
                    inventoryBatchId = batchId, salesPrice = 150m, mrp = 200m, taxRatePercent = 18m, isPriceIncludingTax = true,
                },
            },
        }));
        Assert.Equal(150m, sale.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(0m, sale.GetProperty("totalTaxAmount").GetDecimal());
        Assert.Equal("Receipt", sale.GetProperty("document").GetProperty("documentType").GetString());
    }

    [Fact]
    public async Task PayableSwitch_KeepsLegacyLotsAndSettlesNewBillsOnce()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        await ReceivePurchaseOrderLotAsync(client, supplier);
        var before = await BalancesAsync(client, supplier);
        var oldCount = before.GetProperty("purchaseReceipts").GetArrayLength();
        Assert.True(oldCount > 0);
        var switchRequest = new { operationKey = Guid.NewGuid().ToString() };
        await JsonAsync(await client.PutAsJsonAsync("/api/shops/current/supplier-payable-basis", switchRequest));
        await JsonAsync(await client.PutAsJsonAsync("/api/shops/current/supplier-payable-basis", switchRequest));

        var (lot, _) = await ReceiveTaxInclusiveLotAsync(client, supplier);
        var unbilled = await BalancesAsync(client, supplier);
        Assert.Equal(oldCount, unbilled.GetProperty("purchaseReceipts").GetArrayLength());
        Assert.Equal(118m, unbilled.GetProperty("unbilledReceiptValue").GetDecimal());
        var posted = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "P-01", Guid.NewGuid(), lot: lot)));
        var id = posted.GetProperty("id").GetGuid();
        var detail = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{id}"));
        Assert.Equal("Posted", detail.GetProperty("payableEffect").GetString());
        var payment = new
        {
            amount = 40m,
            paymentDate = BusinessDates.Today,
            operationKey = Guid.NewGuid().ToString(),
            allocations = new[] { new { targetId = id, targetType = "SupplierBill", amount = 40m } },
        };
        await JsonAsync(await client.PostAsJsonAsync($"/api/suppliers/{supplier}/payments", payment));
        await JsonAsync(await client.PostAsJsonAsync($"/api/suppliers/{supplier}/payments", payment));
        var balances = await BalancesAsync(client, supplier);
        Assert.Equal(0m, balances.GetProperty("unbilledReceiptValue").GetDecimal());
        var bill = Assert.Single(balances.GetProperty("supplierBills").EnumerateArray());
        Assert.Equal(78m, bill.GetProperty("outstandingAmount").GetDecimal());
        using var refusal = await client.PostAsJsonAsync($"/api/supplier-bills/{id}/void",
            new { operationKey = Guid.NewGuid().ToString(), reason = "Allocated bill" });
        Assert.Equal(HttpStatusCode.Conflict, refusal.StatusCode);
        Assert.Contains("SupplierBill.HasAllocations", await refusal.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CostBasis_RecordsAndReversesRecoverableCostWithAnAuditTrail()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var request = new { operationKey = Guid.NewGuid().ToString(), effectiveFrom = BusinessDates.Today };
        await JsonAsync(await client.PutAsJsonAsync("/api/shops/current/inventory-cost-basis", request));
        var (lot, batchId) = await ReceiveTaxInclusiveLotAsync(client, supplier);
        Assert.Equal(118m, await StoredCostAsync(batchId));
        var result = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "C-01", Guid.NewGuid(), lot: lot)));
        Assert.Equal(100m, await StoredCostAsync(batchId));
        var billId = result.GetProperty("id").GetGuid();
        await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-bills/{billId}/void",
            new { operationKey = Guid.NewGuid().ToString(), reason = "Replace the document" }));
        Assert.Equal(118m, await StoredCostAsync(batchId));
        using var services = _factory.Services.CreateScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(2, await db.BatchPriceRevisions.CountAsync(r => r.SupplierBillId == billId));
    }

    [Fact]
    public async Task ConcurrentBillPaymentAndVoid_CompleteWithExactlyOneWinner()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        await SwitchPayablesAsync(client);
        var posted = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "RACE-1", Guid.NewGuid())));
        var id = posted.GetProperty("id").GetGuid();
        var payment = client.PostAsJsonAsync($"/api/suppliers/{supplier}/payments", new
        {
            amount = 20m,
            paymentDate = BusinessDates.Today,
            operationKey = Guid.NewGuid().ToString(),
            allocations = new[] { new { targetId = id, targetType = "SupplierBill", amount = 20m } },
        });
        var reversal = client.PostAsJsonAsync($"/api/supplier-bills/{id}/void",
            new { operationKey = Guid.NewGuid().ToString(), reason = "Concurrent reversal" });
        var replies = await Task.WhenAll(payment, reversal).WaitAsync(TimeSpan.FromSeconds(20));
        using var paid = replies[0];
        using var reversed = replies[1];
        Assert.NotEqual(paid.IsSuccessStatusCode, reversed.IsSuccessStatusCode);
        var refused = paid.IsSuccessStatusCode ? reversed : paid;
        Assert.True(refused.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound or HttpStatusCode.Conflict);
    }

    private static async Task<JsonElement> BalancesAsync(HttpClient client, Guid supplier) =>
        await JsonAsync(await client.GetAsync($"/api/payments/balances?partyType=Supplier&partyId={supplier}"));

    private static async Task<(Guid Lot, Guid Batch)> ReceiveTaxInclusiveLotAsync(HttpClient client, Guid supplier)
    {
        var result = await JsonAsync(await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = $"Tax inclusive goods {Guid.NewGuid():N}",
            barcode = $"T-{Guid.NewGuid():N}",
            batchNumber = "GST-PURCHASE",
            hsnCode = "1006",
            uom = "pcs",
            quantity = 1,
            totalPurchaseCost = 118m,
            purchaseTaxIncluded = true,
            mrp = 150m,
            salesPrice = 140m,
            supplierId = supplier,
        }));
        var batch = result.GetProperty("inventoryBatchId").GetGuid();
        var choices = await JsonAsync(await client.GetAsync($"/api/supplier-bills/unbilled-lots?supplierId={supplier}"));
        var lot = choices.EnumerateArray().Single(l => l.GetProperty("itemId").GetGuid() == result.GetProperty("itemId").GetGuid());
        return (lot.GetProperty("receiptValueId").GetGuid(), batch);
    }

    private async Task<decimal> StoredCostAsync(Guid batchId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batch = await db.InventoryBatches.AsNoTracking().SingleAsync(b => b.Id == batchId);
        return batch.GetProfitCostPrice();
    }
}
