using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Intelibill.Integration.Tests;

public sealed partial class SupplierBillRecordingTests
{
    [Fact]
    public async Task LotPicker_ProvidesCursorAndResolvesExplicitOlderReceipt()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var (first, _) = await ReceiveTaxInclusiveLotAsync(client, supplier);
        var (second, _) = await ReceiveTaxInclusiveLotAsync(client, supplier);
        var url = $"/api/supplier-bills/unbilled-lots/page?supplierId={supplier}&pageSize=1";
        var newest = await JsonAsync(await client.GetAsync(url));
        Assert.Equal(second, newest.GetProperty("items")[0].GetProperty("receiptValueId").GetGuid());
        var older = await JsonAsync(await client.GetAsync($"{url}&cursor={newest.GetProperty("nextCursor").GetGuid()}"));
        Assert.Equal(first, older.GetProperty("items")[0].GetProperty("receiptValueId").GetGuid());
        Assert.Equal(JsonValueKind.Null, older.GetProperty("nextCursor").ValueKind);
        var explicitLot = await JsonAsync(await client.GetAsync($"{url}&receiptValueIds={first}"));
        Assert.Equal(first, explicitLot.GetProperty("items")[0].GetProperty("receiptValueId").GetGuid());
    }

    [Theory]
    [InlineData(2, "NOS")]
    [InlineData(1, "BOX")]
    public async Task LinkLot_RequiresMatchingQuantityAndUnits(int quantity, string unit)
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var (lot, _) = await ReceiveTaxInclusiveLotAsync(client, supplier);
        var request = JsonSerializer.SerializeToNode(Bill(supplier, "MISMATCH", Guid.NewGuid(), lot: lot, quantity: quantity))!;
        request["lines"]![0]!["uqc"] = unit;
        using var response = await client.PostAsJsonAsync("/api/supplier-bills", request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("SupplierBill.LineInvalid", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task LinkLot_DerivesItemIdWhenOmitted_AndRejectsMismatchedItemId()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var (lot, _) = await ReceiveTaxInclusiveLotAsync(client, supplier);
        var unbilled = await JsonAsync(await client.GetAsync($"/api/supplier-bills/unbilled-lots?supplierId={supplier}"));
        var expectedItemId = Assert.Single(unbilled.EnumerateArray(),
            entry => entry.GetProperty("receiptValueId").GetGuid() == lot).GetProperty("itemId").GetGuid();

        var request = Bill(supplier, "DERIVE-ITEM", Guid.NewGuid(), lot: lot);
        var preview = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills/preview", request));
        Assert.Equal(expectedItemId, preview.GetProperty("lines")[0].GetProperty("itemId").GetGuid());

        var mismatch = JsonSerializer.SerializeToNode(Bill(supplier, "WRONG-ITEM", Guid.NewGuid(), lot: lot))!;
        mismatch["lines"]![0]!["itemId"] = Guid.NewGuid();
        using var mismatchResp = await client.PostAsJsonAsync("/api/supplier-bills", mismatch);
        Assert.Equal(HttpStatusCode.BadRequest, mismatchResp.StatusCode);
        Assert.Contains("SupplierBill.LineInvalid", await mismatchResp.Content.ReadAsStringAsync());

        var posted = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", request));
        var detail = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{posted.GetProperty("id").GetGuid()}"));
        Assert.Equal(expectedItemId, detail.GetProperty("lines")[0].GetProperty("itemId").GetGuid());
    }

    [Fact]
    public async Task StandaloneCredit_ShowsAsUnallocatedAndReducesSettlementDueOnce()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        await SwitchPayablesAsync(client);
        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "DUE1", Guid.NewGuid())));
        await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "DUE2", Guid.NewGuid())));
        await JsonAsync(
            await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "CREDIT", Guid.NewGuid(), documentType: "CreditNote")));
        var balances = await BalancesAsync(client, supplier);
        Assert.Equal(118m, balances.GetProperty("unallocatedCredit").GetDecimal());
        Assert.Equal(2, balances.GetProperty("supplierBills").GetArrayLength());
    }

    [Fact]
    public async Task RoundedFullReturn_SettlesOriginalWithoutLotPayable()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        await SwitchPayablesAsync(client);
        var (lot, _) = await ReceiveTaxInclusiveLotAsync(client, supplier);
        var receipt = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{lot}"));
        Assert.Equal(0m, receipt.GetProperty("outstandingAmount").GetDecimal());
        Assert.Equal(118m, receipt.GetProperty("suggestedCreditAmount").GetDecimal());
        var request = JsonSerializer.SerializeToNode(Bill(supplier, "ROUNDED", Guid.NewGuid(), lot: lot, total: 118.50m))!;
        request["roundOff"] = 0.50m;
        var bill = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", request));
        var shipped = await ShipLotsAsync(client, supplier, lot);
        var lineId = shipped.GetProperty("lines")[0].GetProperty("returnLineId").GetGuid();
        var returnId = shipped.GetProperty("returnId").GetGuid();
        var credit = new
        {
            operationKey = Guid.NewGuid().ToString(),
            expectedVersion = shipped.GetProperty("version").GetUInt32(),
            reason = "Full rounded credit",
            lines = new[] { new { returnLineId = lineId, acceptedAmount = 118.50m } },
            creditNotes = new[] { new {
                originalBillId = bill.GetProperty(
                    "id").GetGuid(), supplierDocumentNumber = "RCN1", supplierDocumentDate = BusinessDates.Today,
                roundOff = 0.50m, lines = new[] { new { returnLineId = lineId, taxableValue = 100m } },
            } },
        };
        await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-returns/{returnId}/credit", credit));
        var balances = await BalancesAsync(client, supplier);
        Assert.Equal(0m, balances.GetProperty("supplierBills")[0].GetProperty("outstandingAmount").GetDecimal());
    }

    [Fact]
    public async Task UnbilledPositiveCostPlaceholder_CanReassignAndBill()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        await SwitchPayablesAsync(client);
        var receipt = await JsonAsync(await client.PostAsJsonAsync("/api/inventory/inbound", new
        {
            itemName = "Unassigned goods",
            barcode = $"H-{Guid.NewGuid():N}",
            batchNumber = "UNASSIGNED",
            hsnCode = "1006",
            uom = "pcs",
            quantity = 1,
            totalPurchaseCost = 118m,
            mrp = 150m,
            salesPrice = 140m,
        }));
        var batch = receipt.GetProperty("inventoryBatchId").GetGuid();
        using var reassigned = await client.PostAsJsonAsync(
            $"/api/inventory/batches/{batch}/reassign-supplier",
            new { newSupplierId = supplier });
        reassigned.EnsureSuccessStatusCode();
        var lots = await JsonAsync(await client.GetAsync($"/api/supplier-bills/unbilled-lots?supplierId={supplier}"));
        var lot = lots[0].GetProperty("receiptValueId").GetGuid();
        var posted = await JsonAsync(
            await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "UNASSIGNED", Guid.NewGuid(), lot: lot)));
        Assert.NotEqual(Guid.Empty, posted.GetProperty("id").GetGuid());
    }

    private static async Task SwitchPayablesAsync(HttpClient client) =>
        await JsonAsync(await client.PutAsJsonAsync("/api/shops/current/supplier-payable-basis",
            new { operationKey = Guid.NewGuid().ToString() }));

    [Fact]
    public async Task InventoryCostSwitch_RefusesBackdating()
    {
        var (client, _) = await CreateSut();
        using var scope = client;
        var request = new { operationKey = Guid.NewGuid().ToString(), effectiveFrom = BusinessDates.Today.AddDays(-1) };
        using var response = await client.PutAsJsonAsync("/api/shops/current/inventory-cost-basis", request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
