using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Xml.Linq;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Exports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

#pragma warning disable CA1506 // Keep the existing fixture, setup and assertions together.
[Collection("Integration Tests")]
public sealed partial class TallyInventoryOpeningReadTests(PostgreSqlTestFixture fixture) : IAsyncLifetime
#pragma warning restore CA1506
{
    private readonly ApiWebApplicationFactory _factory = new(fixture);
    private static readonly TimeZoneInfo ShopTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");

    public async ValueTask InitializeAsync() => await _factory.InitializeAsync();

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrackedItemExportCancelsAnAdjustmentVoidedInTheNextMonthExactlyOnce(bool switchToAccountsOnly)
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var shopId = await CreateShopAsync(client, ct);
        var received = await ReceiveStockAsync(client, ct);
        await SetProfileAsync(client, shopId, "ItemInvoice", 0, ct);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batchId = received.GetProperty("inventoryBatchId").GetGuid();
        var batch = await db.InventoryBatches.SingleAsync(row => row.Id == batchId, ct);
        var month = BusinessDates.Today.AddDays(-1);
        var voidDay = new DateOnly(month.Year, month.Month, 1);
        var originalDay = voidDay.AddDays(-1);
        var performedAt = TallyBusinessDates.StartUtc(originalDay, ShopTimeZone).AddHours(12);
        var voidedAt = TallyBusinessDates.StartUtc(voidDay, ShopTimeZone);
        var adjustment = await SeedAdjustmentAsync(db, batch, performedAt, ct);

        var original = Assert.Single(await ExportVouchersAsync(client, originalDay, ct));
        Assert.Equal(adjustment.Id.ToString("D"), original.Attribute("REMOTEID")?.Value);
        Assert.Equal("Create", original.Attribute("ACTION")?.Value);

        if (switchToAccountsOnly)
        {
            await SetProfileAsync(client, shopId, "AccountsOnly", 1, ct);
        }

        await VoidAdjustmentAsync(db, batch, adjustment, voidedAt, ct);
        var cancelled = Assert.Single(await ExportVouchersAsync(client, voidDay, ct));
        Assert.Equal(original.Attribute("REMOTEID")?.Value, cancelled.Attribute("REMOTEID")?.Value);
        Assert.Equal(original.Element("DATE")?.Value, cancelled.Element("DATE")?.Value);
        Assert.Equal("Cancel", cancelled.Attribute("ACTION")?.Value);
        Assert.Empty(await ExportVouchersAsync(client, voidDay, ct));
        Assert.Empty(await ExportVouchersAsync(client, originalDay, ct));
    }

    [Fact]
    public async Task ItemInvoiceRefusesUnbilledStockForTheSelectedShop()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var shopId = await CreateShopAsync(client, ct);
        await ReceiveStockAsync(client, ct);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var day = BusinessDates.Today;
        var export = new TallyInventoryExport(db);

        var blocked = await export.LoadAsync(shopId, day, day, ShopTimeZone, [], (_, _) => "Sales", (_, _) => "Purchase", 100, ct);
        var unrelated = await export.LoadAsync(
            Guid.NewGuid(), day, day, ShopTimeZone, [], (_, _) => "Sales", (_, _) => "Purchase", 100, ct);

        Assert.True(blocked.IsError);
        Assert.Contains(blocked.Errors, error => error.Code == "TallyExport.ItemModeUnbilledStock");
        Assert.False(unrelated.IsError);
        Assert.Empty(unrelated.Value.Vouchers);
    }

    [Fact]
    public async Task OpeningStockIncludesRecordedFractionalReceiptAfterItsCutoffOnly()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var shopId = await CreateShopAsync(client, ct);
        var day = BusinessDates.Today;
        var received = await ReceiveStockAsync(client, ct);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var export = new TallyOpeningBalancesExport(db);

        var before = await export.LoadAsync(shopId, day.AddDays(-1), ShopTimeZone, true, 100, ct);
        var after = await export.LoadAsync(shopId, day, ShopTimeZone, true, 100, ct);
        var limited = await export.LoadAsync(shopId, day, ShopTimeZone, true, 0, ct);

        Assert.False(before.IsError);
        Assert.Empty(before.Value.Stock);
        Assert.False(after.IsError);
        var stock = Assert.Single(after.Value.Stock);
        Assert.Equal(received.GetProperty("inventoryBatchId").GetGuid(), stock.BatchId);
        Assert.Equal(1.25m, stock.Quantity);
        Assert.Equal(100m, stock.Value);
        Assert.True(limited.IsError);
        Assert.Equal("Export.ReadLimitExceeded", limited.FirstError.Code);
    }

    [Fact]
    public async Task OpeningBillOnlyReflectsAllocationsRecordedByTheCutoff()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var shopId = await CreateShopAsync(client, ct);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var owner = await db.ShopMemberships.SingleAsync(row => row.ShopId == shopId, ct);
        var allocationDay = BusinessDates.Today.AddDays(-1);
        var allocationAt = TallyBusinessDates.StartUtc(allocationDay, ShopTimeZone);
        await SeedLateAllocationAsync(db, shopId, owner.UserId, allocationAt, ct);
        var export = new TallyOpeningBalancesExport(db);

        var before = await export.LoadAsync(shopId, allocationDay.AddDays(-1), ShopTimeZone, false, 100, ct);
        var after = await export.LoadAsync(shopId, allocationDay, ShopTimeZone, false, 100, ct);

        Assert.False(before.IsError);
        Assert.False(after.IsError);
        var partyBefore = Assert.Single(before.Value.Parties);
        var partyAfter = Assert.Single(after.Value.Parties);
        Assert.Equal(70m, partyBefore.Balance);
        Assert.Equal(70m, partyAfter.Balance);
        Assert.Equal(100m, Assert.Single(partyBefore.Bills).Balance);
        Assert.Equal(70m, Assert.Single(partyAfter.Bills).Balance);
    }

    [Fact]
    public async Task ItemExportOnlyMovesRestockableGoodsOnReturnAndVoid()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var shopId = await CreateShopAsync(client, ct);
        var received = await ReceiveStockAsync(client, ct);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batchId = received.GetProperty("inventoryBatchId").GetGuid();
        var batch = await db.InventoryBatches.SingleAsync(row => row.Id == batchId, ct);
        var returnDay = BusinessDates.Today.AddDays(-2);
        var voidDay = returnDay.AddDays(1);
        await SeedMixedReturnAsync(db, batch, returnDay, voidDay, ct);
        var export = new TallyInventoryExport(db);

        var receivedBack = await export.LoadAsync(
            shopId, returnDay, returnDay, ShopTimeZone, [], (_, _) => "Sales", (_, _) => "Purchase", 100, ct);
        var reversed = await export.LoadAsync(
            shopId, voidDay, voidDay, ShopTimeZone, [], (_, _) => "Sales", (_, _) => "Purchase", 100, ct);

        Assert.False(receivedBack.IsError);
        Assert.False(reversed.IsError);
        var entry = Assert.Single(Assert.Single(receivedBack.Value.Vouchers).Inventory);
        var reversal = Assert.Single(Assert.Single(reversed.Value.Vouchers).Inventory);
        Assert.True(entry.IsStockIn);
        Assert.False(reversal.IsStockIn);
        Assert.Equal(0.25m, entry.Quantity);
        Assert.Equal(entry.Quantity, reversal.Quantity);
    }

    [Fact]
    public async Task SupplierStockJournalAllocatesFrozenLotCostAcrossSeparateShipmentWindows()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var shopId = await CreateShopAsync(client, ct);
        var supplier = await JsonAsync(await client.PostAsJsonAsync("/api/suppliers", new
        {
            name = "Shipment Supplier",
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            registrationType = "Regular",
            gstin = TestTaxProfile.NewGstin(),
            isActive = true,
        }, ct), ct);
        var supplierId = supplier.GetProperty("supplierId").GetGuid();
        var received = await ReceiveStockAsync(client, ct, supplierId, 100.01m);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var batchId = received.GetProperty("inventoryBatchId").GetGuid();
        var batch = await db.InventoryBatches.SingleAsync(row => row.Id == batchId, ct);
        var receipt = await db.PurchaseReceiptValues.SingleAsync(row => row.InventoryBatchId == batchId, ct);
        var shipDay = BusinessDates.Today.AddDays(-2);
        await SeedShipmentAsync(db, batch, receipt, shipDay.AddDays(-1), "SHIP-1", 0m, ct);
        await SeedShipmentAsync(db, batch, receipt, shipDay, "SHIP-2", 41m, ct);
        var export = new TallyInventoryExport(db);

        var result = await export.LoadAsync(
            shopId, shipDay, shipDay, ShopTimeZone, [], (_, _) => "Sales", (_, _) => "Purchase", 100, ct);

        Assert.False(result.IsError);
        var voucher = Assert.Single(result.Value.Vouchers);
        var stock = Assert.Single(voucher.Inventory);
        Assert.Equal("SHIP-2", voucher.Number);
        Assert.Equal(0.625m, stock.Quantity);
        Assert.False(stock.IsStockIn);
        Assert.Equal(80.008m, stock.Rate);
        Assert.Equal(50m, stock.Amount);
    }

    [Fact]
    public async Task ItemInvoiceExport_SucceedsForLinkedBillWithoutItemId_AndForPreExistingNullItemIdLine()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var shopId = await CreateShopAsync(client, ct);
        await SetProfileAsync(client, shopId, "ItemInvoice", 0, ct);
        var supplierId = await CreateSupplierAsync(client, "Item Export Supplier", ct);
        var received = await ReceiveStockAsync(client, ct, supplierId, 118m);
        var itemId = received.GetProperty("itemId").GetGuid();
        var lotId = await SingleUnbilledLotIdAsync(client, supplierId, ct);
        var day = BusinessDates.Today;

        // Omit itemId on the receipt-linked bill so the API must derive it from the linked lot.
        var billId = await RecordLinkedBillWithoutItemIdAsync(client, supplierId, lotId, "ITEM-OMIT-01", day, ct);
        var detail = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{billId}", ct), ct);
        Assert.Equal(itemId, detail.GetProperty("lines")[0].GetProperty("itemId").GetGuid());

        var vouchers = await ExportVouchersAsync(client, day, ct);
        var purchase = Assert.Single(vouchers, v => v.Attribute("VCHTYPE")?.Value == "Purchase");
        Assert.Equal(billId.ToString("D"), purchase.Attribute("REMOTEID")?.Value);
        Assert.NotEmpty(purchase.Descendants("BATCHALLOCATIONS.LIST"));

        // Pre-existing bill line with NULL item_id still exports cleanly; mismatched item_id still refuses.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.ExecuteSqlAsync(
            $"UPDATE supplier_bill_lines SET item_id = NULL WHERE supplier_bill_id = {billId}", ct);

        var exportUrl = $"/api/exports/tally?from={day:yyyy-MM-dd}&to={day:yyyy-MM-dd}&scope=Vouchers";
        using var legacyExport = await client.GetAsync(exportUrl, ct);
        var legacyBody = await legacyExport.Content.ReadAsStringAsync(ct);
        Assert.True(legacyExport.IsSuccessStatusCode, legacyBody);
        Assert.Contains("ITEM-OMIT-01", legacyBody, StringComparison.Ordinal);

        var otherItem = await ReceiveStockAsync(client, ct, supplierId, 50m, "Wheat");
        var otherItemId = otherItem.GetProperty("itemId").GetGuid();
        var otherLotId = await SingleUnbilledLotIdAsync(client, supplierId, ct);
        await RecordLinkedBillWithoutItemIdAsync(client, supplierId, otherLotId, "ITEM-OTHER-02", day, ct);
        await db.Database.ExecuteSqlAsync(
            $"UPDATE supplier_bill_lines SET item_id = {otherItemId} WHERE supplier_bill_id = {billId}", ct);

        using var mismatchExport = await client.GetAsync(exportUrl, ct);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, mismatchExport.StatusCode);
        Assert.Contains("Export.VoucherInvalid", await mismatchExport.Content.ReadAsStringAsync(ct));
    }

    private static async Task<Guid> CreateSupplierAsync(HttpClient client, string name, CancellationToken ct)
    {
        var supplier = await JsonAsync(await client.PostAsJsonAsync("/api/suppliers", new
        {
            name,
            address = "42 MG Road",
            city = "Bengaluru",
            stateCode = "29",
            pin = "560001",
            registrationType = "Regular",
            gstin = TestTaxProfile.NewGstin(),
            isActive = true,
        }, ct), ct);
        return supplier.GetProperty("supplierId").GetGuid();
    }

    private static async Task<Guid> SingleUnbilledLotIdAsync(HttpClient client, Guid supplierId, CancellationToken ct)
    {
        var unbilled = await JsonAsync(await client.GetAsync($"/api/supplier-bills/unbilled-lots?supplierId={supplierId}", ct), ct);
        return Assert.Single(unbilled.EnumerateArray()).GetProperty("receiptValueId").GetGuid();
    }

    private static async Task<Guid> RecordLinkedBillWithoutItemIdAsync(
        HttpClient client, Guid supplierId, Guid lotId, string number, DateOnly day, CancellationToken ct)
    {
        var posted = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", new
        {
            supplierId,
            documentType = "Invoice",
            supplierDocumentNumber = number,
            supplierDocumentDate = day,
            bookingDate = day,
            documentTotal = 118m,
            operationKey = Guid.NewGuid().ToString(),
            lines = new[]
            {
                new
                {
                    receiptValueId = lotId,
                    itemId = (Guid?)null,
                    description = "Rice",
                    hsnSac = "1006",
                    uqc = "KGS",
                    quantity = 1.25m,
                    supplyClass = "Taxable",
                    taxableValue = 100m,
                    ratePercent = 18m,
                    itcEligibility = "Eligible",
                    itcNature = "Inputs",
                },
            },
        }, ct), ct);
        return posted.GetProperty("id").GetGuid();
    }

    private static async Task<Guid> CreateShopAsync(HttpClient client, CancellationToken ct)
    {
        var registration = await JsonAsync(await client.EnrollAsync(new
        {
            email = $"tally-inventory-{Guid.NewGuid():N}@test.com",
            password = "Pass123!Aa",
            firstName = "Test",
            lastName = "Owner",
            phoneNumber = $"+91{Random.Shared.NextInt64(1_000_000_000, 9_999_999_999)}",
        }), ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", registration.GetProperty("accessToken").GetString());

        var shop = await JsonAsync(await client.PostAsJsonAsync("/api/shops", new
        {
            name = $"Tally {Guid.NewGuid():N}",
            address = "42 MG Road",
            city = "Bengaluru",
            state = "Karnataka",
            pincode = "560001",
            gstNumber = TestTaxProfile.NewGstin(),
            taxProfile = TestTaxProfile.Regular,
        }, ct), ct);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", shop.GetProperty("accessToken").GetString());
        return shop.GetProperty("activeShopId").GetGuid();
    }

    private static async Task SetProfileAsync(HttpClient client, Guid shopId, string invoiceMode, int version, CancellationToken ct)
    {
        using var response = await client.PutAsJsonAsync($"/api/shops/{shopId}/tally-profile", new
        {
            companyName = "Tally QA",
            invoiceMode,
            walkInHandling = "CashLedger",
            salesLedgerMode = "Single",
            defaultGodownName = "Main Location",
            voucherTypeNames = new Dictionary<string, string>(),
            version,
        }, ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(ct));
    }

    private static async Task<InventoryAdjustment> SeedAdjustmentAsync(
        ApplicationDbContext db, InventoryBatch batch, DateTimeOffset performedAt, CancellationToken ct)
    {
        var result = InventoryAdjustment.Create(
            batch.ShopId, batch.ItemId, batch.Id, "ADJ-TALLY-1", InventoryAdjustmentDirection.Decrease, InventoryAdjustmentReason.Damaged,
            0.25m, 80m, 20m, 1.25m, 1m, 1.25m, 1m, performedAt, batch.CreatedBy, null, batch.CreatedBy);
        Assert.False(result.IsError);
        db.InventoryAdjustments.Add(result.Value);
        await db.SaveChangesAsync(ct);
        return result.Value;
    }

    private static async Task VoidAdjustmentAsync(
        ApplicationDbContext db, InventoryBatch batch, InventoryAdjustment adjustment, DateTimeOffset voidedAt, CancellationToken ct)
    {
        var reversal = StockTransaction.Create(
            batch.ShopId, batch.ItemId, batch.Id, StockTransactionType.Reversal, 0.25m, adjustment.AdjustmentNumber,
            null, voidedAt, batch.CreatedBy, batch.CreatedBy);
        Assert.False(reversal.IsError);
        db.StockTransactions.Add(reversal.Value);
        Assert.False(adjustment.Void(voidedAt, batch.CreatedBy, "Entered in error", reversal.Value.Id).IsError);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<XElement[]> ExportVouchersAsync(HttpClient client, DateOnly date, CancellationToken ct)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/exports/tally/batches", new { from = date, to = date, scope = "Vouchers", mode = "OnlyNew" }, ct);
        var xml = await response.Content.ReadAsStringAsync(ct);
        Assert.True(response.IsSuccessStatusCode, xml);
        return XDocument.Parse(xml).Descendants("VOUCHER").ToArray();
    }

    private static async Task SeedLateAllocationAsync(
        ApplicationDbContext db, Guid shopId, Guid actorId, DateTimeOffset allocationAt, CancellationToken ct)
    {
        var paidAt = allocationAt.AddDays(-2);
        var paidOn = BusinessDates.Of(paidAt);
        var buyer = Customer.Create(shopId, "Opening Buyer", "9876500012", null);
        var sale = TestSales.Create(shopId, "LATE-ALLOCATION", buyer.Id, buyer.Name, null,
            PaymentMethod.Credit, paidAt, 0m, 100m, 100m, 0m, []);
        var due = CustomerLedgerEntry.Create(shopId, buyer.Id, sale.Id, CustomerLedgerEntryType.SaleDue, 100m, paidOn, null, actorId);
        var payment = CustomerLedgerEntry.Create(
            shopId, buyer.Id, null, CustomerLedgerEntryType.PaymentReceived, 30m, paidOn, null, actorId);
        Assert.False(due.IsError);
        Assert.False(payment.IsError);
        var receipt = PaymentReceipt.Record(shopId, PaymentPartyType.Customer, buyer.Id, 30m, ReceiptTenderMethod.Cash,
            null, null, paidOn, paidAt, null, payment.Value.Id, null, actorId);
        Assert.False(receipt.IsError);
        var allocation = PaymentAllocation.Create(receipt.Value, sale.Id, 30m, actorId);
        Assert.False(allocation.IsError);
        db.AddRange(buyer, sale, due.Value, payment.Value, receipt.Value, allocation.Value);
        db.Entry(allocation.Value).Property(row => row.CreatedAt).CurrentValue = allocationAt;
        await db.SaveChangesAsync(ct);
    }

    private static async Task SeedMixedReturnAsync(
        ApplicationDbContext db, InventoryBatch batch, DateOnly returnDay, DateOnly voidDay, CancellationToken ct)
    {
        var shopId = batch.ShopId;
        var actor = batch.CreatedBy;
        var returnedAt = TallyBusinessDates.StartUtc(returnDay, ShopTimeZone);
        var originalAt = returnedAt.AddDays(-1);
        var goods = SaleItem.CreateGoods(shopId, batch.ItemId, batch.Id, "Rice", "RICE", 1m, 80m, 100m, 110m, 0m, false, false);
        var spoiled = SaleItem.CreateGoods(shopId, batch.ItemId, batch.Id, "Rice", "RICE", 1m, 80m, 100m, 110m, 0m, false, false);
        var sale = TestSales.Create(shopId, "SALE-WASTAGE", null, null, null,
            PaymentMethod.Cash, originalAt, 200m, 0m, 200m, 0m, [goods, spoiled]);
        var returned = SaleReturn.Record(
            shopId, sale.Id, "RETURN-WASTAGE", returnedAt, BusinessDay.InDefaultZone(returnedAt), actor, null,
            0m, 0m, 0m, null, 50m, 0m, null, null,
            [
                new(shopId, goods.Id, 0.25m, SaleReturnCondition.Restockable, 80m, 100m, 0m, false, 25m, 0m, 25m, 0m, "No refund"),
                new(shopId, spoiled.Id, 0.25m, SaleReturnCondition.Wastage, 80m, 100m, 0m, false, 25m, 0m, 25m, 0m, "Spoiled goods"),
            ]);
        Assert.False(returned.IsError, returned.IsError ? returned.FirstError.Description : null);
        Assert.False(returned.Value.Void(TallyBusinessDates.StartUtc(voidDay, ShopTimeZone), voidDay, actor, "Entered in error").IsError);
        db.AddRange(sale, returned.Value);
        await db.SaveChangesAsync(ct);
    }

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static async Task SeedShipmentAsync(
        ApplicationDbContext db, InventoryBatch batch, PurchaseReceiptValue receipt, DateOnly date,
        string number, decimal proposedCredit, CancellationToken ct)
#pragma warning restore IB1004
    {
        var shop = batch.ShopId;
        var actor = batch.CreatedBy;
        var shippedAt = TallyBusinessDates.StartUtc(date, ShopTimeZone);
        var movement = StockTransaction.Create(
            shop, batch.ItemId, batch.Id, StockTransactionType.SupplierReturn, -0.625m, number, null, shippedAt, actor, actor);
        Assert.False(movement.IsError);
        Assert.NotNull(receipt.SupplierId);
        var shipment = SupplierReturn.Create(
            shop, receipt.SupplierId.Value, number, "Returned to supplier", actor, shippedAt, date, ShopTimeZone.Id, "Shop", "Supplier");
        Assert.False(shipment.IsError);
        var line = SupplierReturnLine.Create(
            shop, shipment.Value.Id, receipt.Id, batch.Id, batch.ItemId, null, 0.625m, proposedCredit,
            receipt.ReceivedQuantity, receipt.EffectiveTotalCost, "Rice", "KGS", null, movement.Value.Id);
        Assert.False(line.IsError);
        Assert.False(shipment.Value.AddLine(line.Value).IsError);
        db.AddRange(movement.Value, shipment.Value);
        await db.SaveChangesAsync(ct);
    }

    private static async Task<JsonElement> ReceiveStockAsync(
        HttpClient client,
        CancellationToken ct,
        Guid? supplierId = null,
        decimal totalPurchaseCost = 100m,
        string itemName = "Rice") =>
        await JsonAsync(await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName,
            barcode = $"TALLY-{Guid.NewGuid():N}",
            batchNumber = "STOCK-01",
            hsnCode = "1006",
            uom = "kg",
            quantity = 1.25m,
            totalPurchaseCost,
            supplierId,
            mrp = 125m,
            salesPrice = 110m,
        }, ct), ct);

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using (response)
        {
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(ct));
            return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
    }
}
