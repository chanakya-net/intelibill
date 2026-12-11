using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Integration.Tests;

public sealed partial class SupplierBillRecordingTests
{
    [Fact]
    public async Task ReturnCreditUsesOriginalIssuerAfterSupplierRegistrationChanges()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var lot = await ReceivePurchaseOrderLotAsync(client, supplier, quantity: 2);
        var bill = await JsonAsync(await client.PostAsJsonAsync(
            "/api/supplier-bills", Bill(supplier, "ORIGINAL", Guid.NewGuid(), lot: lot, quantity: 2)));
        var billId = bill.GetProperty("id").GetGuid();
        var original = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{billId}"));
        var shipment = await ShipLotsAsync(client, supplier, lot);
        await ChangeSupplierRegistrationAsync(client, supplier, "Composition");

        var returnId = shipment.GetProperty("returnId").GetGuid();
        var returnLine = Assert.Single(shipment.GetProperty("lines").EnumerateArray()).GetProperty("returnLineId").GetGuid();
        var accepted = await JsonAsync(await client.PostAsJsonAsync($"/api/supplier-returns/{returnId}/credit", new
        {
            operationKey = Guid.NewGuid().ToString(),
            expectedVersion = shipment.GetProperty("version").GetUInt32(),
            reason = "Supplier accepted the return",
            lines = new[] { new { returnLineId = returnLine, acceptedAmount = 59m } },
            creditNotes = new[]
            {
                new
                {
                    originalBillId = billId,
                    supplierDocumentNumber = "CN-SNAPSHOT",
                    supplierDocumentDate = BusinessDates.Today,
                    lines = new[] { new { returnLineId = returnLine, taxableValue = 50m } },
                },
            },
        }));

        var noteId = Assert.Single(accepted.GetProperty("creditNotes").EnumerateArray()).GetProperty("id").GetGuid();
        var note = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{noteId}"));
        AssertIssuerMatches(original, note);
        Assert.Equal(4.50m, note.GetProperty("cgstTotal").GetDecimal());
        Assert.Equal(0m, note.GetProperty("igstTotal").GetDecimal());

        using var services = _factory.Services.CreateScope();
        var db = services.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var inward = await db.GstInwardLines.AsNoTracking().SingleAsync(line => line.SupplierBillId == noteId);
        Assert.Equal(original.GetProperty("supplierGstin").GetString(), inward.SupplierGstin);
        Assert.Equal(-4.50m, inward.Cgst);
        Assert.Equal(0m, inward.Igst);
    }

    [Theory]
    [InlineData("CreditNote", "29", 9, 0)]
    [InlineData("DebitNote", "33", 0, 18)]
    public async Task ManuallyLinkedNotesPreviewAndRecordUnderOriginalIssuer(
        string documentType, string placeOfSupply, decimal cgst, decimal igst)
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var invoice = SupplierDocumentRequest(supplier, "Invoice", "INPUT", placeOfSupply: placeOfSupply);
        var bill = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", invoice));
        var originalBillId = bill.GetProperty("id").GetGuid();
        var original = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{originalBillId}"));
        await ChangeSupplierRegistrationAsync(client, supplier, "Regular");

        var note = SupplierDocumentRequest(supplier, documentType, "LINKED-NOTE", originalBillId);
        var preview = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills/preview", note));
        AssertIssuerMatches(original, preview);
        Assert.Equal(cgst, preview.GetProperty("cgstTotal").GetDecimal());
        Assert.Equal(igst, preview.GetProperty("igstTotal").GetDecimal());

        var posted = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", note));
        var detail = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{posted.GetProperty("id").GetGuid()}"));
        AssertIssuerMatches(original, detail);
        Assert.Equal(cgst, detail.GetProperty("cgstTotal").GetDecimal());
        Assert.Equal(igst, detail.GetProperty("igstTotal").GetDecimal());
    }

    [Fact]
    public async Task LinkedNoteIsRecordedBesideAnExpenseInvoiceWithTheOriginalIssuerAndSameDocumentKey()
    {
        var (client, supplier) = await CreateSut();
        using var scope = client;
        var bill = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", Bill(supplier, "SOURCE", Guid.NewGuid())));
        var originalId = bill.GetProperty("id").GetGuid();
        var original = await JsonAsync(await client.GetAsync($"/api/supplier-bills/{originalId}"));
        await ChangeSupplierRegistrationAsync(client, supplier, "Regular");
        var date = BusinessDates.Today;
        await JsonAsync(await client.PostAsJsonAsync("/api/expenses", new
        {
            categoryName = "Maintenance",
            amount = 118m,
            paidTo = "Original supplier",
            expenseDate = date,
            treatment = "Operating",
            operationKey = Guid.NewGuid().ToString(),
            gst = new
            {
                supplierName = "Original supplier",
                supplierGstin = original.GetProperty("supplierGstin").GetString(),
                billNumber = "cn/12",
                billDate = date,
                hsnSac = "998313",
                supplyClass = "Taxable",
                taxableValue = 100m,
                ratePercent = 18m,
                itcEligibility = "Eligible",
            },
        }));

        // An expense is always an invoice, so the supplier's credit note with the same number is a different document.
        var note = SupplierDocumentRequest(supplier, "CreditNote", "CN-0012", originalId);
        var recorded = await JsonAsync(await client.PostAsJsonAsync("/api/supplier-bills", note));
        Assert.NotEqual(Guid.Empty, recorded.GetProperty("id").GetGuid());
    }

    private static object SupplierDocumentRequest(
        Guid supplier,
        string type,
        string number,
        Guid? original = null,
        string? placeOfSupply = null) => new
        {
            supplierId = supplier,
            documentType = type,
            supplierDocumentNumber = number,
            supplierDocumentDate = BusinessDates.Today,
            originalBillId = original,
            placeOfSupplyStateCode = placeOfSupply,
            documentTotal = 118m,
            operationKey = Guid.NewGuid().ToString(),
            lines = new[]
        {
            new
            {
                description = "Goods",
                hsnSac = "1006",
                uqc = "NOS",
                quantity = 1,
                supplyClass = "Taxable",
                taxableValue = 100m,
                ratePercent = 18m,
                itcEligibility = "Eligible",
                itcNature = "Inputs",
            },
        },
        };

    private static async Task ChangeSupplierRegistrationAsync(HttpClient client, Guid supplier, string registrationType)
    {
        var newGstin = TestTaxProfile.NewGstin("27");
        await JsonAsync(await client.PutAsJsonAsync($"/api/suppliers/{supplier}", new
        {
            name = "Current supplier",
            legalName = "Current legal name",
            address = "42 Market Road",
            city = "Mumbai",
            pin = "400001",
            stateCode = "27",
            gstin = newGstin,
            registrationType,
            isActive = true,
        }));
    }

    private static void AssertIssuerMatches(JsonElement original, JsonElement note)
    {
        Assert.Equal(original.GetProperty("supplierGstin").GetString(), note.GetProperty("supplierGstin").GetString());
        Assert.Equal(original.GetProperty("supplierStateCode").GetString(), note.GetProperty("supplierStateCode").GetString());
        Assert.Equal(original.GetProperty("supplierLegalName").GetString(), note.GetProperty("supplierLegalName").GetString());
        Assert.Equal(
            original.GetProperty("supplierRegistrationType").GetString(),
            note.GetProperty("supplierRegistrationType").GetString());
        Assert.Equal(
            original.GetProperty("placeOfSupplyStateCode").GetString(),
            note.GetProperty("placeOfSupplyStateCode").GetString());
        Assert.Equal(original.GetProperty("isInterstate").GetBoolean(), note.GetProperty("isInterstate").GetBoolean());
    }
}
