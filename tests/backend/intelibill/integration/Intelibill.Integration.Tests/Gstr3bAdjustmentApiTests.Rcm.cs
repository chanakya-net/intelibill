using System.Net;

namespace Intelibill.Integration.Tests;

public sealed partial class Gstr3bAdjustmentApiTests
{
    [Fact]
    public async Task RcmOffset_RequiresProvenSourceAndSharesRemainingTaxAcrossPeriods()
    {
        using var shop = await OpenShopAsync();
        using var otherShop = await OpenShopAsync();
        Clock.Set(Utc(2026, 10, 15, 8, 0));
        var expense = await RecordRcmExpenseAsync(shop, "RCM-01", selfInvoice: "SI-01");
        var missingEvidence = await RecordRcmExpenseAsync(shop, "RCM-02", selfInvoice: null);
        var foreignExpense = await RecordRcmExpenseAsync(otherShop, "RCM-04", selfInvoice: "SI-04");
        Clock.Set(Utc(2026, 12, 5, 8, 0));

        await ExpectErrorAsync(shop, Adjustments, Offset(Guid.NewGuid(), 9m),
            HttpStatusCode.BadRequest, "Gstr3b.RcmOffsetSourceUnavailable");
        await ExpectErrorAsync(shop, Adjustments, Offset(foreignExpense, 9m),
            HttpStatusCode.BadRequest, "Gstr3b.RcmOffsetSourceUnavailable");
        await ExpectErrorAsync(shop, Adjustments, Offset(missingEvidence, 9m),
            HttpStatusCode.BadRequest, "Gstr3b.RcmOffsetSourceUnavailable");
        await ExpectErrorAsync(shop, $"{Route}/2026-09/adjustments", Offset(expense, 9m),
            HttpStatusCode.BadRequest, "Gstr3b.RcmOffsetSourceUnavailable");
        await ExpectErrorAsync(shop, Adjustments, Offset(expense, 10m),
            HttpStatusCode.Conflict, "Gstr3b.RcmOffsetExceedsEligible");

        var operationId = Guid.NewGuid();
        var first = await PostAsync(shop, Adjustments, Offset(expense, 5m, operationId));
        await ExpectErrorAsync(shop, Adjustments, Offset(expense, 5m, operationId, "TAX-02"),
            HttpStatusCode.Conflict, "Operation.PayloadMismatch");
        await ExpectErrorAsync(shop, Adjustments, Offset(missingEvidence, 5m, operationId),
            HttpStatusCode.Conflict, "Operation.PayloadMismatch");
        await ExpectErrorAsync(shop, $"{Route}/2026-11/adjustments", Offset(expense, 5m),
            HttpStatusCode.Conflict, "Gstr3b.RcmOffsetExceedsEligible");
        var later = await PostAsync(shop, $"{Route}/2026-11/adjustments", Offset(expense, 4m));
        Assert.Equal(expense, later.GetProperty("rcmDocumentId").GetGuid());

        using var laterWorksheet = await GetJsonAsync(shop, $"{Route}?period=2026-11");
        var rcm = Assert.Single(laterWorksheet.RootElement.GetProperty("current").GetProperty("rows").EnumerateArray(),
            row => row.GetProperty("code").GetString() == "R4A3");
        Assert.Equal(4m, rcm.GetProperty("books").GetProperty("cgst").GetDecimal());

        var id = first.GetProperty("id").GetGuid();
        var reversed = await PostAsync(shop, $"{Route}/adjustments/{id}/reverse",
            new { operationId = Guid.NewGuid(), reason = "Returned to available credit" });
        Assert.Equal(expense, reversed.GetProperty("rcmDocumentId").GetGuid());
        Assert.Equal(first.GetProperty("offsetReference").GetString(), reversed.GetProperty("offsetReference").GetString());
        await PostAsync(shop, $"{Route}/2026-12/adjustments", Offset(expense, 5m));
    }

    [Fact]
    public async Task ConcurrentRcmOffsetsAgainstASource_InDifferentMonthsCannotClaimTheSameTax()
    {
        using var shop = await OpenShopAsync();
        Clock.Set(Utc(2026, 10, 15, 8, 0));
        var expense = await RecordRcmExpenseAsync(shop, "RCM-03", selfInvoice: "SI-03");
        Clock.Set(Utc(2026, 12, 5, 8, 0));

        var before = SendAsync(shop, HttpMethod.Post, Adjustments, Offset(expense, 9m));
        var after = SendAsync(shop, HttpMethod.Post, $"{Route}/2026-11/adjustments", Offset(expense, 9m));
        await Task.WhenAll(before, after);
        using var first = await before;
        using var second = await after;
        var responses = new[] { first, second };
        Assert.Single(responses, response => response.IsSuccessStatusCode);
        var refused = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Contains("Gstr3b.RcmOffsetExceedsEligible", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private static object Offset(Guid documentId, decimal tax, Guid? operationId = null, string reference = "TAX-01") =>
        new
        {
            operationId = operationId ?? Guid.NewGuid(),
            row = "R4A3",
            basis = "RcmOffset",
            cgst = tax,
            sgst = tax,
            reason = "Recipient tax paid",
            rcmDocumentId = documentId,
            offsetReference = reference,
        };

    private static async Task<Guid> RecordRcmExpenseAsync(Shop shop, string billNumber, string? selfInvoice)
    {
        var date = new DateOnly(2026, 10, 15);
        var result = await PostAsync(shop, "/api/expenses", new
        {
            categoryName = "Services",
            amount = 100m,
            paidTo = "Local supplier",
            expenseDate = date,
            treatment = "Operating",
            operationKey = Guid.NewGuid(),
            gst = new
            {
                supplierName = "Local supplier",
                supplierRegistrationType = "Unregistered",
                supplierStateCode = "29",
                billNumber,
                billDate = date,
                hsnSac = "998313",
                reverseCharge = true,
                supplyClass = "Taxable",
                taxableValue = 100m,
                ratePercent = 18m,
                itcEligibility = "Eligible",
                externalSelfInvoiceNumber = selfInvoice,
                externalSelfInvoiceDate = selfInvoice is null ? (DateOnly?)null : date,
            },
        });
        return result.GetProperty("id").GetGuid();
    }
}
