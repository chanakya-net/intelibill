using System.Globalization;
using System.Net;
using System.Text.Json;
using Intelibill.Domain.Enums;

namespace Intelibill.Integration.Tests;

[Collection("Integration Tests")]
public sealed class GstInwardCarryForwardTests(PostgreSqlTestFixture fixture) : GstReturnTestBase(fixture)
{
    private static readonly DateOnly October = new(2026, 10, 1);
    private static readonly DateOnly Booking = new(2026, 10, 28);

    [Theory]
    [InlineData("gstr3b", GstReturnType.Gstr3b, 202611, GstPeriodKind.Month)]
    [InlineData("gstr3b", GstReturnType.Gstr3b, 202610, GstPeriodKind.Quarter)]
    [InlineData("gstr1", GstReturnType.Gstr1, 202610, GstPeriodKind.Month)]
    [InlineData("iff", GstReturnType.Iff, 202610, GstPeriodKind.Month)]
    public async Task ReopenedFinancialMonth_CarriesInwardBillOnlyForFiledGstr3b(
        string slug, GstReturnType type, int target, GstPeriodKind kind)
    {
        using var shop = await OpenShopAsync();
        var starts = kind == GstPeriodKind.Quarter ? new DateOnly(2026, 7, 1) : October;
        var booking = kind == GstPeriodKind.Quarter ? new DateOnly(2026, 8, 28) : Booking;
        var filedOn = kind == GstPeriodKind.Quarter ? new DateOnly(2026, 10, 2) : new DateOnly(2026, 11, 2);
        Clock.Set(Utc(booking.Year, booking.Month, booking.Day, 8, 0));
        if (type == GstReturnType.Iff || kind == GstPeriodKind.Quarter)
        {
            await DeclareQrmpAsync(shop, starts);
        }

        var supplier = await AddSupplierAsync(shop);

        Clock.Set(Utc(filedOn.Year, filedOn.Month, filedOn.Day, 10, 0));
        await FilePeriodAsync(shop, slug, type, kind, starts, filedOn);
        if (type != GstReturnType.Iff)
        {
            await ReopenMonthAsync(shop, booking);
        }

        var postingPeriodsBefore = await PostingMonthCountAsync(shop);
        var payload = Bill(supplier, "IN-0001", booking: booking);
        var preview = await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/supplier-bills/preview", payload));
        Assert.Equal(target, preview.GetProperty("returnPeriod").GetInt32());
        Assert.Equal(postingPeriodsBefore, await PostingMonthCountAsync(shop));

        var recorded = await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/supplier-bills", payload));
        var bill = recorded.GetProperty("id").GetGuid();
        using var detail = await GetJsonAsync(shop, $"/api/supplier-bills/{bill}");
        Assert.Equal(target, detail.RootElement.GetProperty("returnPeriod").GetInt32());
        Assert.Equal(booking, DateOnly.Parse(detail.RootElement.GetProperty("bookingDate").GetString()!, CultureInfo.InvariantCulture));

        var period = await ScalarAsync<int>(
            "SELECT return_period FROM gst_inward_lines WHERE supplier_bill_id = @id", ("id", bill));
        Assert.Equal(target, period);
    }

    [Fact]
    public async Task CarryForwardTargetMustAlsoBeOpenForFinancialPosting()
    {
        using var shop = await OpenShopAsync();
        var supplier = await AddSupplierAsync(shop);
        Clock.Set(Utc(2026, 12, 2, 10, 0));
        await FileOctoberAsync(shop, "gstr3b", GstReturnType.Gstr3b);
        await ReopenOctoberAsync(shop);
        await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/posting-periods/2026-11/close", new
        {
            operationKey = Guid.NewGuid().ToString(),
            reason = "November financial period closed",
        }));

        using var result = await SendAsync(shop, HttpMethod.Post, "/api/supplier-bills", Bill(supplier, "IN-0002"));
        Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
        Assert.Contains("PostingPeriod.Closed", await result.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExpensesKeepReversalInTheOriginalReportingMonthAndRefuseWhenItHasFiled()
    {
        using var shop = await OpenShopAsync();
        var supplier = await AddSupplierAsync(shop);
        Clock.Set(Utc(2026, 10, 28, 8, 0));
        var original = await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/expenses", Expense(supplier, "E-01")));
        var originalId = original.GetProperty("id").GetGuid();

        Clock.Set(Utc(2026, 11, 2, 10, 0));
        await FileOctoberAsync(shop, "gstr3b", GstReturnType.Gstr3b);
        await ReopenOctoberAsync(shop);

        using var refused = await SendAsync(
            shop, HttpMethod.Post, $"/api/expenses/{originalId}/correct", Expense(supplier, "E-01"));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("GstReturn.DocumentInFiledReturn", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var late = await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/expenses", Expense(supplier, "E-02")));
        var lateId = late.GetProperty("id").GetGuid();
        Assert.Equal(202611, await ScalarAsync<int>(
            "SELECT return_period FROM gst_inward_lines WHERE expense_id = @id", ("id", lateId)));

        var corrected = await CheckAsync(await SendAsync(shop, HttpMethod.Post, $"/api/expenses/{lateId}/correct",
            Expense(supplier, "E-02")));
        var correctedId = corrected.GetProperty("id").GetGuid();
        Assert.Equal(202611, await ScalarAsync<int>(
            "SELECT return_period FROM gst_inward_lines WHERE expense_id = @id", ("id", correctedId)));
        Assert.Equal(202611, await ScalarAsync<int>(
            "SELECT return_period FROM gst_inward_lines WHERE expense_id = @id AND reverses_line_id IS NOT NULL",
            ("id", lateId)));
    }

    [Fact]
    public async Task BillVoidAndSupplierReturnCreditAssignTheirNewFactsToAnUnfiledMonth()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 10, 28, 8, 0));
        var supplier = await AddSupplierAsync(shop);
        var voidable = await PostBillAsync(shop, supplier, "VOID-ME");
        var lot = await ReceiveLotAsync(shop, supplier);
        var original = await PostBillAsync(shop, supplier, "RETURN-ME", lot);
        var shipment = await ShipLotAsync(shop, supplier, lot);

        Clock.Set(Utc(2026, 11, 2, 10, 0));
        await FileOctoberAsync(shop, "gstr3b", GstReturnType.Gstr3b);
        await ReopenOctoberAsync(shop);

        // Exercise the posting paths with business dates in the reopened period.
        Clock.Set(Utc(2026, 10, 30, 10, 0));
        await CheckAsync(await SendAsync(shop, HttpMethod.Post, $"/api/supplier-bills/{voidable}/void", new
        {
            operationKey = Guid.NewGuid().ToString(),
            reason = "Supplier cancelled the purchase document",
        }));
        var credit = await CheckAsync(await SendAsync(shop, HttpMethod.Post, $"/api/supplier-returns/{shipment.Id}/credit", new
        {
            operationKey = Guid.NewGuid().ToString(),
            expectedVersion = shipment.Version,
            reason = "Supplier provided credit",
            lines = new[] { new { returnLineId = shipment.Line, acceptedAmount = 59m } },
            creditNotes = new[]
            {
                new
                {
                    originalBillId = original,
                    supplierDocumentNumber = "CN-01",
                    supplierDocumentDate = Booking,
                    lines = new[] { new { returnLineId = shipment.Line, taxableValue = 50m } },
                },
            },
        }));

        var creditBill = credit.GetProperty("creditNotes")[0].GetProperty("id").GetGuid();
        Assert.Equal(202611, await ScalarAsync<int>(
            "SELECT return_period FROM gst_inward_lines WHERE supplier_bill_id = @id AND reverses_line_id IS NOT NULL",
            ("id", voidable)));
        Assert.Equal(202611, await ScalarAsync<int>(
            "SELECT return_period FROM gst_inward_lines WHERE supplier_bill_id = @id", ("id", creditBill)));
    }

    private static async Task<Guid> ReceiveLotAsync(Shop shop, Guid supplier)
    {
        await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/inventory/inbound", new
        {
            itemName = "Inward GST fixture",
            barcode = $"GST-{Guid.NewGuid():N}",
            hsnCode = "1006",
            uom = "pcs",
            batchNumber = "GST-FILING",
            quantity = 2m,
            totalPurchaseCost = 200m,
            mrp = 150m,
            salesPrice = 120m,
            supplierId = supplier,
        }));
        using var lots = await GetJsonAsync(shop, $"/api/supplier-bills/unbilled-lots?supplierId={supplier}");
        return Assert.Single(lots.RootElement.EnumerateArray()).GetProperty("receiptValueId").GetGuid();
    }

    private static async Task<(Guid Id, Guid Line, uint Version)> ShipLotAsync(Shop shop, Guid supplier, Guid lot)
    {
        using var receipt = await GetJsonAsync(shop, $"/api/purchase-receipts/{lot}");
        var shipped = await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/supplier-returns", new
        {
            operationKey = Guid.NewGuid().ToString(),
            supplierId = supplier,
            reason = "Send one damaged unit back",
            lines = new[]
            {
                new
                {
                    receiptValueId = lot, expectedReceiptVersion = receipt.RootElement.GetProperty("receiptVersion").GetUInt32(),
                    expectedBatchVersion = receipt.RootElement.GetProperty("batchVersion").GetUInt32(),
                    quantity = 1m, proposedCreditAmount = 59m,
                },
            },
        }));
        var id = shipped.GetProperty("returnId").GetGuid();
        using var detail = await GetJsonAsync(shop, $"/api/supplier-returns/{id}");
        return (id, detail.RootElement.GetProperty("lines")[0].GetProperty("returnLineId").GetGuid(),
            detail.RootElement.GetProperty("version").GetUInt32());
    }

    private Task FileOctoberAsync(Shop shop, string slug, GstReturnType type) =>
        FilePeriodAsync(shop, slug, type, GstPeriodKind.Month, October, new DateOnly(2026, 11, 2));

    private async Task FilePeriodAsync(Shop shop, string slug, GstReturnType type, GstPeriodKind kind, DateOnly start, DateOnly filedOn)
    {
        var hash = await ComputeCurrentHashAsync(shop, type, kind, start);
        var period = start.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        await PrepareReturnAsync(shop, slug, period, hash);
        await FileReturnAsync(shop, slug, period, hash, filedOn);
    }

    private static Task ReopenOctoberAsync(Shop shop) => ReopenMonthAsync(shop, October);

    private static async Task ReopenMonthAsync(Shop shop, DateOnly month) =>
        await CheckAsync(await SendAsync(shop, HttpMethod.Post, $"/api/posting-periods/{month:yyyy-MM}/reopen", new
        {
            operationKey = Guid.NewGuid().ToString(),
            reason = "Reopen financial period for late postings",
            acknowledgeFiledReturn = true,
        }));

    private static async Task<Guid> AddSupplierAsync(Shop shop)
    {
        var response = await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/suppliers", new
        {
            name = "Registered inward supplier",
            address = "42 MG Road",
            city = "Bengaluru",
            pin = "560001",
            stateCode = "29",
            registrationType = "Regular",
            gstin = TestTaxProfile.NewGstin(),
            isActive = true,
        }));
        return response.GetProperty("supplierId").GetGuid();
    }

    private static async Task<Guid> PostBillAsync(Shop shop, Guid supplier, string number, Guid? lot = null)
    {
        var bill = await CheckAsync(await SendAsync(shop, HttpMethod.Post, "/api/supplier-bills", Bill(supplier, number, lot)));
        return bill.GetProperty("id").GetGuid();
    }

    private static object Bill(Guid supplier, string number, Guid? lot = null, DateOnly? booking = null) => new
    {
        supplierId = supplier,
        documentType = "Invoice",
        supplierDocumentNumber = number,
        supplierDocumentDate = booking ?? Booking,
        bookingDate = booking ?? Booking,
        documentTotal = 118m,
        operationKey = Guid.NewGuid().ToString(),
        lines = new[]
        {
            new
            {
                receiptValueId = lot, description = "Goods", hsnSac = "1006", uqc = "NOS",
                quantity = lot.HasValue ? 2m : 1m, supplyClass = "Taxable",
                taxableValue = 100m, ratePercent = 18m, itcEligibility = "Eligible", itcNature = "Inputs",
            },
        },
    };

    private static object Expense(Guid supplier, string number) => new
    {
        categoryName = "Repairs",
        amount = 118m,
        paidTo = "Registered inward supplier",
        expenseDate = Booking,
        treatment = "Operating",
        operationKey = Guid.NewGuid().ToString(),
        gst = new
        {
            supplierId = supplier,
            billNumber = number,
            billDate = Booking,
            hsnSac = "998313",
            supplyClass = "Taxable",
            taxableValue = 100m,
            ratePercent = 18m,
            itcEligibility = "Eligible",
        },
    };

    private Task<long> PostingMonthCountAsync(Shop shop) =>
        ScalarAsync<long>("SELECT count(*) FROM posting_periods WHERE shop_id = @shop", ("shop", shop.ShopId));

    private static async Task<JsonElement> CheckAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {body}");
            return JsonSerializer.Deserialize<JsonElement>(body);
        }
    }
}
