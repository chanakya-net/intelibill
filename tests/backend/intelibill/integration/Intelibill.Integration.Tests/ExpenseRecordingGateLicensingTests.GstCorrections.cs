using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Integration.Tests;

public sealed partial class ExpenseRecordingGateLicensingTests
{
    [Theory]
    [InlineData("add", true)]
    [InlineData("remove", true)]
    [InlineData("number", true)]
    [InlineData("date", true)]
    [InlineData("supplier", true)]
    [InlineData("add", false)]
    [InlineData("remove", false)]
    [InlineData("number", false)]
    [InlineData("supplier", false)]
    [InlineData("same", true)]
    public async Task GstCorrectionChangesRequireFullAccessWhenTheyReplaceTheSource(string change, bool restricted)
    {
        using var host = CreateHost();
        await host.InitializeAsync();
        using var client = CreateClient(host);
        var shop = await CreateShopAsync(client);
        var expiry = _clock.Now.AddMinutes(5);
        await ApplyAsync(await BindAsync(shop), expiry);
        await EnforceAsync(shop);
        var date = BusinessDates.Of(_clock.Now);
        var gst = new GstCorrectionDocument(date, "BILL-0042", TestTaxProfile.NewGstin());
        var originalGst = change == "add" ? null : gst;
        using var created = await client.PostAsJsonAsync("/api/expenses", GstCorrectionExpense(date, originalGst), Ct);
        var originalId = (await ReadSuccessAsync(created)).GetProperty("id").GetGuid();

        if (restricted)
        {
            _clock.Now = expiry;
        }

        var requestedGst = change switch
        {
            "remove" => null,
            "number" => gst with { BillNumber = "BILL-0043" },
            "date" => gst with { BillDate = date.AddDays(-1) },
            "supplier" => gst with { SupplierGstin = TestTaxProfile.NewGstin() },
            "same" => gst with { BillNumber = "bill/42" },
            _ => gst,
        };
        using var correction = await client.PostAsJsonAsync(
            $"/api/expenses/{originalId}/correct", GstCorrectionExpense(date, requestedGst), Ct);

        if (restricted && change != "same")
        {
            await AssertProblemAsync(correction, HttpStatusCode.Conflict, "Expense.CorrectionSourceIneligible");
            await using var db = Open(Migrator);
            var original = await db.Expenses.AsNoTracking().SingleAsync(expense => expense.Id == originalId, Ct);
            Assert.False(original.IsVoided);
            Assert.Equal(1, await db.Expenses.CountAsync(expense => expense.ShopId == shop, Ct));
            Assert.Equal(originalGst is null ? 0 : 1, await db.GstInwardLines.CountAsync(line => line.ShopId == shop, Ct));
            return;
        }

        var corrected = await ReadSuccessAsync(correction);
        Assert.Equal(originalId, corrected.GetProperty("originalExpenseId").GetGuid());
        Assert.Equal(requestedGst is not null, corrected.TryGetProperty("gst", out _));
    }

    private static object GstCorrectionExpense(DateOnly date, GstCorrectionDocument? gst) => new
    {
        categoryName = "Rent",
        amount = 118m,
        paidTo = "Landlord",
        expenseDate = date,
        treatment = "Operating",
        operationKey = Guid.NewGuid().ToString(),
        gst = gst is null ? null : new
        {
            supplierName = "Original landlord",
            gst.SupplierGstin,
            gst.BillNumber,
            gst.BillDate,
            hsnSac = "998313",
            supplyClass = "Taxable",
            taxableValue = 100m,
            ratePercent = 18m,
            itcEligibility = "Eligible",
        },
    };

    private sealed record GstCorrectionDocument(DateOnly BillDate, string BillNumber, string SupplierGstin);
}
