using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class SupplierBillRecordingTests
{
    private const string CostBasisBatchNumber = "FROZEN-COST";
    private const string CostBasisItemName = "Cost basis goods";

    [Fact]
    public async Task CostBasis_BillAndVoidAffectOnlyLaterRecordedSaleCosts()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var today = BusinessDates.Today;
        var barcode = $"COST-{Guid.NewGuid():N}";
        var (lot, batch) = await ReceiveCostBasisStockAsync(client, supplier, barcode);

        var beforeBill = await SellCostBasisStockAsync(client, batch, barcode);
        var beforeReport = await ReadCostBasisReportAsync(client, today, today);
        var beforeEconomics = beforeReport.GetProperty("summary").GetProperty("economics");
        Assert.Equal(29.50m, beforeEconomics.GetProperty("cogs").GetDecimal());
        Assert.Contains("purchase-tax-recoverability-unmodeled", Limitations(beforeEconomics));

        await JsonAsync(await client.PutAsJsonAsync("/api/shops/current/inventory-cost-basis",
            new { operationKey = Guid.NewGuid().ToString(), effectiveFrom = today }));
        var bill = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills",
            Bill(supplier, "COST-1", Guid.NewGuid(), lot: lot, quantity: 4)));
        var afterBill = await SellCostBasisStockAsync(client, batch, barcode);

        var billId = bill.GetProperty("id").GetGuid();
        await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-bills/{billId}/void",
            new { operationKey = Guid.NewGuid().ToString(), reason = "Supplier voided the document" }));
        var afterVoid = await SellCostBasisStockAsync(client, batch, barcode);

        var sales = new[] { beforeBill, afterBill, afterVoid };
        await using var services = _factory.Services.CreateAsyncScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var frozenCosts = await db.SaleItems.AsNoTracking().Where(item => sales.Contains(item.SaleId))
            .ToDictionaryAsync(item => item.SaleId, item => item.CostPrice);
        Assert.Equal([29.50m, 25m, 29.50m], sales.Select(saleId => frozenCosts[saleId]));

        var report = await ReadCostBasisReportAsync(client, today.AddDays(-1), today);
        var rows = report.GetProperty("items").EnumerateArray()
            .ToDictionary(row => row.GetProperty("saleId").GetGuid(),
                row => row.GetProperty("economics").GetProperty("cogs").GetDecimal());
        Assert.Equal(3, rows.Count);
        Assert.All(sales, id => Assert.Equal(frozenCosts[id], rows[id]));
        var economics = report.GetProperty("summary").GetProperty("economics");
        Assert.Equal(84m, economics.GetProperty("cogs").GetDecimal());
        Assert.Contains("cost-basis-switched-mid-period", Limitations(economics));
    }

    [Fact]
    public async Task CostBasis_BillForTheGoodsKeptAfterAReturn_SpreadsItsCreditOverTheKeptUnits()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var (lot, batch) = await ReceiveCostBasisStockAsync(client, supplier, $"COST-{Guid.NewGuid():N}");
        var source = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{lot}"));
        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", new
        {
            operationKey = Guid.NewGuid().ToString(),
            supplierId = supplier,
            reason = "Returned one damaged unit before the invoice arrived",
            lines = new[]
            {
                new
                {
                    receiptValueId = lot,
                    expectedReceiptVersion = source.GetProperty("receiptVersion").GetUInt32(),
                    expectedBatchVersion = source.GetProperty("batchVersion").GetUInt32(),
                    quantity = 1,
                    proposedCreditAmount = 29.5m,
                },
            },
        }));
        await JsonAsync(await client.PutAsJsonAsync("/api/shops/current/inventory-cost-basis",
            new { operationKey = Guid.NewGuid().ToString(), effectiveFrom = BusinessDates.Today }));

        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills",
            Bill(supplier, "COST-KEPT", Guid.NewGuid(), lot: lot, quantity: 3)));

        // The invoice's ₹18 of input tax covers the three units kept, not the four received.
        await using var services = _factory.Services.CreateAsyncScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var recoverable = await db.InventoryBatches.AsNoTracking()
            .Where(row => row.Id == batch)
            .Select(row => row.RecoverableTaxPerUnit)
            .SingleAsync();
        Assert.Equal(6m, recoverable);
    }

    private static async Task<(Guid Lot, Guid Batch)> ReceiveCostBasisStockAsync(HttpClient client, Guid supplier, string barcode)
    {
        var intake = await JsonAsync(await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = CostBasisItemName,
            barcode,
            batchNumber = CostBasisBatchNumber,
            hsnCode = "1006",
            uom = "pcs",
            quantity = 4,
            totalPurchaseCost = 118m,
            purchaseTaxIncluded = true,
            salesPrice = 118m,
            mrp = 150m,
            taxRatePercent = 18m,
            taxIncluded = true,
            supplierId = supplier,
        }));
        var item = intake.GetProperty("itemId").GetGuid();
        var lots = await JsonAsync(await client.GetAsync($"/api/supplier-bills/unbilled-lots?supplierId={supplier}"));
        var lot = Assert.Single(lots.EnumerateArray(), candidate => candidate.GetProperty("itemId").GetGuid() == item);
        return (lot.GetProperty("receiptValueId").GetGuid(), intake.GetProperty("inventoryBatchId").GetGuid());
    }

    private static async Task<Guid> SellCostBasisStockAsync(HttpClient client, Guid batch, string barcode)
    {
        var sale = await JsonAsync(await client.PostAsJsonAsync("/api/sales", new
        {
            idempotencyKey = Guid.NewGuid().ToString("N"),
            paymentMethod = (int)PaymentMethod.Cash,
            paidAmount = 118m,
            dueAmount = 0m,
            items = new[]
            {
                new
                {
                    barcode,
                    batchNumber = CostBasisBatchNumber,
                    itemName = CostBasisItemName,
                    quantity = 1m,
                    inventoryBatchId = batch,
                    salesPrice = 118m,
                    mrp = 150m,
                    taxRatePercent = 18m,
                    isPriceIncludingTax = true,
                },
            },
        }));
        return sale.GetProperty("saleId").GetGuid();
    }

    private static async Task<JsonElement> ReadCostBasisReportAsync(HttpClient client, DateOnly from, DateOnly to) =>
        await JsonAsync(await client.GetAsync($"/api/sales/profit-loss?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}"));

    private static IEnumerable<string?> Limitations(JsonElement economics) =>
        economics.GetProperty("limitations").EnumerateArray().Select(value => value.GetString());
}
