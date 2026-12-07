using System.Net;
using System.Net.Http.Json;
using Intelibill.Tests.Fixtures;

namespace Intelibill.Integration.Tests;

public sealed partial class SupplierBillRecordingTests
{
    [Fact]
    public async Task ConcurrentBillAndExpenseForTheSameDocumentProduceOnePosting()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var date = BusinessDates.Today;
        var expense = new
        {
            categoryName = "Maintenance",
            amount = 118m,
            paidTo = "Invoice supplier",
            expenseDate = date,
            treatment = "Operating",
            operationKey = Guid.NewGuid().ToString(),
            gst = new
            {
                supplierId = supplier,
                billNumber = "inv-15",
                billDate = date,
                hsnSac = "998313",
                supplyClass = "Taxable",
                taxableValue = 100m,
                ratePercent = 18m,
                itcEligibility = "Eligible",
            },
        };

        var responses = await Task.WhenAll(
            client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "INV/00015", Guid.NewGuid())),
            client.PostAsJsonAsync("/api/expenses", expense));
        using var bill = responses[0];
        using var expenseResponse = responses[1];

        Assert.Single(responses, response => response.IsSuccessStatusCode);
        var duplicate = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        var expected = ReferenceEquals(duplicate, bill) ? "SupplierBill.DuplicateDocument" : "Expense.GstBillDuplicate";
        Assert.Contains(expected, await duplicate.Content.ReadAsStringAsync());
    }
}
