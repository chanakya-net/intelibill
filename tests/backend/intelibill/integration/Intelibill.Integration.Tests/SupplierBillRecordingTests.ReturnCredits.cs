using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Services.Exports;
using Intelibill.Infrastructure.Services.Time;
using Intelibill.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class SupplierBillRecordingTests
{
    [Fact]
    public async Task ReturnForBilledLot_FreezesDebitNoteAndRequiresSupplierCreditNote()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var lot = await ReceivePurchaseOrderLotAsync(client, supplier, quantity: 2);
        var bill = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills",
            Bill(supplier, "INV-004", Guid.NewGuid(), lot: lot, quantity: 2)));
        var billId = bill.GetProperty("id").GetGuid();
        var source = await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{lot}"));
        var shipped = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", new
        {
            operationKey = Guid.NewGuid().ToString(),
            supplierId = supplier,
            reason = "Returned one damaged unit",
            lines = new[]
            {
                new
                {
                    receiptValueId = lot, expectedReceiptVersion = source.GetProperty("receiptVersion").GetUInt32(),
                    expectedBatchVersion = source.GetProperty("batchVersion").GetUInt32(), quantity = 1, proposedCreditAmount = 59,
                },
            },
        }));
        var id = shipped.GetProperty("returnId").GetGuid();
        var note = await JsonAsync(await client.GetAsync($"/api/supplier-returns/{id}/debit-note"));
        Assert.StartsWith("PDN/", note.GetProperty("number").GetString());
        Assert.Equal(50m, note.GetProperty("lines")[0].GetProperty("taxableValue").GetDecimal());
        Assert.Equal(4.5m, note.GetProperty("lines")[0].GetProperty("cgst").GetDecimal());
        Assert.Equal(billId, note.GetProperty("lines")[0].GetProperty("originalBillId").GetGuid());
        var refreshed = await JsonAsync(await client.GetAsync($"/api/supplier-returns/{id}"));
        var version = refreshed.GetProperty("version").GetUInt32();
        var lineId = refreshed.GetProperty("lines")[0].GetProperty("returnLineId").GetGuid();

        var request = new
        {
            operationKey = Guid.NewGuid().ToString(),
            expectedVersion = version,
            reason = "Supplier accepted the return",
            lines = new[] { new { returnLineId = lineId, acceptedAmount = 59 } },
        };
        using var missing = await client.PostAsJsonAsync($"/api/supplier-returns/{id}/credit", request);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("SupplierReturn.CreditNoteRequired", await missing.Content.ReadAsStringAsync());

        var accepted = await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-returns/{id}/credit", new
        {
            request.operationKey,
            request.expectedVersion,
            request.reason,
            request.lines,
            creditNotes = new[]
            {
                new
                {
                    originalBillId = billId, supplierDocumentNumber = "CN-001", supplierDocumentDate = BusinessDates.Today,
                    lines = new[] { new { returnLineId = lineId, taxableValue = 50m } },
                },
            },
        }));
        Assert.Equal("CreditAccepted", accepted.GetProperty("status").GetString());
        using var services = _factory.Services.CreateScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var reversal = await db.Database.SqlQuery<decimal>($"""
            SELECT taxable_value AS "Value" FROM gst_inward_lines
            WHERE supplier_bill_id <> {billId} AND doc_number = 'CN-001'
            """).SingleAsync();
        Assert.Equal(-50m, reversal);
    }

    [Fact]
    public async Task ReturnCredit_TwoOriginalBillsAfterBasisSwitch_PostsEachCreditExactlyOnce()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var receiptLot = await ReceivePurchaseOrderLotAsync(client, supplier, quantity: 2);
        var first = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills",
            Bill(supplier, "INV-OLD", Guid.NewGuid(), lot: receiptLot, quantity: 2)));
        await JsonAsync(await client.PutAsJsonAsync("/api/shops/current/supplier-payable-basis",
            new { operationKey = Guid.NewGuid().ToString() }));
        var billLot = await ReceivePurchaseOrderLotAsync(client, supplier, quantity: 2);
        var second = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills",
            Bill(supplier, "INV-NEW", Guid.NewGuid(), lot: billLot, quantity: 2)));
        var oldBill = first.GetProperty("id").GetGuid();
        var newBill = second.GetProperty("id").GetGuid();

        var shipment = await ShipLotsAsync(client, supplier, receiptLot, billLot);
        var returnId = shipment.GetProperty("returnId").GetGuid();
        var lines = shipment.GetProperty("lines").EnumerateArray().ToArray();
        var expectedVersion = shipment.GetProperty("version").GetUInt32();
        Assert.Equal(2, lines.Length);
        foreach (var line in lines)
        {
            var expected = line.GetProperty("receiptValueId").GetGuid() == receiptLot ? oldBill : newBill;
            Assert.Equal(expected, line.GetProperty("currentOriginalBillId").GetGuid());
        }

        var accept = new
        {
            operationKey = Guid.NewGuid().ToString(),
            expectedVersion,
            reason = "Supplier accepted both returns",
            lines = lines.Select(line => new { returnLineId = line.GetProperty("returnLineId").GetGuid(), acceptedAmount = 59m }).ToArray(),
            creditNotes = lines.Select(line =>
            {
                var originalBillId = line.GetProperty("currentOriginalBillId").GetGuid();
                return new
                {
                    originalBillId,
                    supplierDocumentNumber = originalBillId == oldBill ? "CN-OLD" : "CN-NEW",
                    supplierDocumentDate = BusinessDates.Today,
                    lines = new[] { new { returnLineId = line.GetProperty("returnLineId").GetGuid(), taxableValue = 50m } },
                };
            }).ToArray(),
        };
        var accepted = await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-returns/{returnId}/credit", accept));
        Assert.Equal("CreditAccepted", accepted.GetProperty("status").GetString());
        Assert.Equal(2, accepted.GetProperty("creditNotes").GetArrayLength());

        using var services = _factory.Services.CreateScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var creditNotes = await db.Database.SqlQuery<ReturnCreditPosting>($"""
            SELECT supplier_document_number AS "Number", payable_effect AS "Effect"
            FROM supplier_bills WHERE supplier_return_id = {returnId} ORDER BY supplier_document_number
            """).ToListAsync();
        Assert.Equal(new[]
        {
            new ReturnCreditPosting("CN-NEW", "POSTED"),
            new ReturnCreditPosting("CN-OLD", "CARRIED_BY_RETURN_CREDIT"),
        }, creditNotes);
        var ledger = await db.Database.SqlQuery<string>($"""
            SELECT entry_type AS "Value" FROM supplier_ledger_entries
            WHERE supplier_id = {supplier} AND amount = -59 ORDER BY entry_type
            """).ToListAsync();
        Assert.Equal(["BILL_RECORDED", "SUPPLIER_RETURN_CREDIT"], ledger);
        await AssertTallyProjectsEachAcceptedCreditOnceAsync(db, supplier);
    }

    private static async Task AssertTallyProjectsEachAcceptedCreditOnceAsync(ApplicationDbContext db, Guid supplierId)
    {
        var shop = await db.Suppliers.Where(supplier => supplier.Id == supplierId).Select(supplier => supplier.ShopId).SingleAsync();
        var profile = new TallyProfileDto("Test", "AccountsOnly", "CashLedger", "Single", "Main Location",
            new Dictionary<string, string>(), 0, []);
        await using var snapshot = await new ExportReadStore(db).OpenSnapshotAsync(CancellationToken.None);
        var supplemental = new TallySupplementalVouchers(db, new BusinessClock(TimeProvider.System));

        var result = await supplemental.ReadAsync(shop, BusinessDates.Today, BusinessDates.Today, TimeProvider.System.GetUtcNow(),
            new TallyLedgerResolver(profile, []), 100, CancellationToken.None);

        Assert.False(result.IsError, result.IsError ? result.FirstError.Description : null);
        var credits = result.Value.Vouchers.Where(voucher => voucher.Type == "Debit Note").OrderBy(voucher => voucher.Number).ToArray();
        Assert.Equal(["CN-NEW", "CN-OLD"], credits.Select(voucher => voucher.Number));
        Assert.All(credits, voucher => Assert.Equal(59m, voucher.Debits));
    }

    [Fact]
    public async Task Record_LotPartlyShippedBack_LinksABillForTheKeptGoodsAndRefusesMore()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var lot = await ReceivePurchaseOrderLotAsync(client, supplier, quantity: 10);
        await ShipLotsAsync(client, supplier, lot);
        await ShipLotsAsync(client, supplier, lot);

        using var tooMany = await client.PostAsJsonAsync(
            "/api/supplier-bills",
            Bill(supplier, "INV-PART-9", Guid.NewGuid(), lot: lot, quantity: 9));
        var kept = await JsonAsync(await client.PostAsJsonAsync(
            "/api/supplier-bills",
            Bill(supplier, "INV-PART-8", Guid.NewGuid(), lot: lot, quantity: 8)));

        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Contains("SupplierBill.LineInvalid", await tooMany.Content.ReadAsStringAsync());
        var billId = kept.GetProperty("id").GetGuid();
        var detail = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{billId}"));
        Assert.Equal(lot, detail.GetProperty("lines")[0].GetProperty("receiptValueId").GetGuid());
        var unbilled = await JsonAsync(await client.GetAsync($"/api/supplier-bills/unbilled-lots?supplierId={supplier}"));
        Assert.DoesNotContain(unbilled.EnumerateArray(), entry => entry.GetProperty("receiptValueId").GetGuid() == lot);
    }

    private static async Task<JsonElement> ShipLotsAsync(HttpClient client, Guid supplier, params Guid[] lotIds)
    {
        var sources = await Task.WhenAll(lotIds.Select(async id => await JsonAsync(await client.GetAsync($"/api/purchase-receipts/{id}"))));
        var shipped = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-returns", new
        {
            operationKey = Guid.NewGuid().ToString(),
            supplierId = supplier,
            reason = "Returned one damaged unit from each lot",
            lines = sources.Select(source => new
            {
                receiptValueId = source.GetProperty("receiptValueId").GetGuid(),
                expectedReceiptVersion = source.GetProperty("receiptVersion").GetUInt32(),
                expectedBatchVersion = source.GetProperty("batchVersion").GetUInt32(),
                quantity = 1,
                proposedCreditAmount = 59,
            }).ToArray(),
        }));
        return await JsonAsync(await client.GetAsync($"/api/supplier-returns/{shipped.GetProperty("returnId").GetGuid()}"));
    }

    private sealed record ReturnCreditPosting(string Number, string Effect);

}
