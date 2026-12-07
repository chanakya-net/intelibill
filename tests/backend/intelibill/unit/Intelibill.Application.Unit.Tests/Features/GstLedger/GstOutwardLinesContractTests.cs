using System.Globalization;
using System.Text.Json;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.GstLedger;

/// <summary>
/// Pins GstOutwardProjection.ForInvoice against every valid invoice document case in
/// tests/contracts/offline-invoice-document-v3.json using tests/contracts/gst-outward-lines-v1.json.
/// </summary>
public sealed class GstOutwardLinesContractTests
{
    private const string InvoiceContractFile = "offline-invoice-document-v3.json";
    private const string LedgerContractFile = "gst-outward-lines-v1.json";

    public static TheoryData<string> ValidCaseNames()
    {
        using var contract = LoadContract(InvoiceContractFile);
        var names = new TheoryData<string>();
        foreach (var testCase in contract.RootElement.GetProperty("cases").EnumerateArray())
        {
            if (!testCase.TryGetProperty("expectedError", out _))
            {
                names.Add(testCase.GetProperty("name").GetString()!);
            }
        }

        return names;
    }

    [Fact]
    public void GoldenContract_CoversEveryValidOfflineInvoiceCase()
    {
        using var invoiceContract = LoadContract(InvoiceContractFile);
        using var ledgerContract = LoadContract(LedgerContractFile);

        var expectedNames = invoiceContract.RootElement
            .GetProperty("cases")
            .EnumerateArray()
            .Where(c => !c.TryGetProperty("expectedError", out _))
            .Select(c => c.GetProperty("name").GetString()!)
            .ToArray();
        var goldenNames = ledgerContract.RootElement
            .GetProperty("cases")
            .EnumerateArray()
            .Select(c => c.GetProperty("name").GetString()!)
            .ToArray();

        Assert.Equal(expectedNames, goldenNames);
    }

    [Theory]
    [MemberData(nameof(ValidCaseNames))]
    public void ForInvoice_MatchesGoldenOutwardLedgerRows(string caseName)
    {
        using var invoiceContract = LoadContract(InvoiceContractFile);
        using var ledgerContract = LoadContract(LedgerContractFile);

        var root = invoiceContract.RootElement;
        var testCase = root.GetProperty("cases")
            .EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == caseName);
        var goldenCase = ledgerContract.RootElement
            .GetProperty("cases")
            .EnumerateArray()
            .Single(c => c.GetProperty("name").GetString() == caseName);

        var shopId = Guid.NewGuid();
        var document = BuildDocument(shopId, root, testCase, out var saleId);
        var returnPeriod = new GstReturnMonth(ledgerContract.RootElement.GetProperty("returnPeriod").GetInt32());

        var rows = GstOutwardProjection.ForInvoice(shopId, saleId, document, returnPeriod);
        var expectedRows = goldenCase.GetProperty("rows").EnumerateArray().ToArray();

        Assert.Equal(expectedRows.Length, rows.Count);
        for (var i = 0; i < expectedRows.Length; i++)
        {
            AssertRowMatches(shopId, saleId, expectedRows[i], rows[i]);
        }

        if (rows.Count > 0)
        {
            Assert.Equal(
                document.Totals.TaxableValue + document.Totals.ExemptValue,
                rows.Sum(r => r.TaxableValue));
            Assert.Equal(
                document.Totals.TotalTax,
                rows.Sum(r => r.Igst + r.Cgst + r.SgstUtgst + r.Cess));
        }
    }

    private static IssuedInvoiceSnapshot BuildDocument(
        Guid shopId,
        JsonElement root,
        JsonElement testCase,
        out Guid saleId)
    {
        var issuedAt = DateTimeOffset.Parse(root.GetProperty("issuedAt").GetString()!, CultureInfo.InvariantCulture);
        var profile = ParseProfile(root.GetProperty("sellers").GetProperty(testCase.GetProperty("seller").GetString()!));
        var customer = ParseCustomer(shopId, testCase.GetProperty("customer"));
        var inputs = testCase.GetProperty("lines").EnumerateArray().ToList();
        var lines = inputs.Select(line => ParseLine(shopId, line)).ToList();
        var documentUnits = new Dictionary<Guid, string>();
        var supplyClasses = new Dictionary<Guid, GstSupplyClass>();

        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].ItemId is { } itemId && OptionalString(inputs[i], "documentUnit") is { } unit)
            {
                documentUnits[itemId] = unit;
            }

            var classKey = lines[i].LineType == SaleLineType.Service ? lines[i].ServiceId : lines[i].ItemId;
            if (classKey is { } key && OptionalString(inputs[i], "supplyClass") is { } rawClass)
            {
                supplyClasses[key] = Enum.Parse<GstSupplyClass>(rawClass);
            }
        }

        var saleResult = Sale.Record(
            shopId,
            Guid.NewGuid(),
            "key",
            "hash",
            "A/2627/000001",
            lines,
            customer?.Id,
            OptionalString(testCase, "saleCustomerName"),
            OptionalString(testCase, "saleCustomerPhone"),
            PaymentMethod.Cash,
            lines.Sum(l => l.TotalAmount!.Value),
            0m,
            issuedAt,
            BusinessDay.InDefaultZone(issuedAt));
        Assert.False(saleResult.IsError, saleResult.IsError ? saleResult.FirstError.Code : null);

        saleId = saleResult.Value.Id;
        var built = InvoiceDocumentBuilder.Build(
            new InvoiceIssueContext(
                profile,
                customer,
                PlaceOfSupplyStateCode: null,
                issuedAt,
                new FiscalYear(root.GetProperty("fiscalYearStart").GetInt32()),
                documentUnits,
                SupplyClasses: supplyClasses),
            saleResult.Value);
        Assert.False(built.IsError, built.IsError ? built.FirstError.Code : null);
        return built.Value;
    }

    private static void AssertRowMatches(
        Guid shopId,
        Guid saleId,
        JsonElement expected,
        GstOutwardLine actual)
    {
        Assert.Equal(shopId, actual.ShopId);
        Assert.Equal(saleId, actual.SaleId);
        Assert.Null(actual.SaleReturnId);
        Assert.Null(actual.ReversesLineId);
        Assert.Equal(expected.GetProperty("gstin").GetString(), actual.Gstin);
        Assert.Equal(expected.GetProperty("sellerTaxRegime").GetString(), actual.SellerTaxRegime.ToString());
        Assert.Equal(expected.GetProperty("docKind").GetString(), actual.DocKind.ToString());
        Assert.Equal(expected.GetProperty("entryKind").GetString(), actual.EntryKind.ToString());
        Assert.Equal(expected.GetProperty("docType").GetString(), actual.DocType.ToString());
        Assert.Equal(expected.GetProperty("docSeries").GetString(), actual.DocSeries);
        Assert.Equal(expected.GetProperty("docNumber").GetString(), actual.DocNumber);
        Assert.Equal(
            DateOnly.Parse(expected.GetProperty("docDate").GetString()!, CultureInfo.InvariantCulture),
            actual.DocDate);
        Assert.Equal(expected.GetProperty("returnPeriod").GetInt32(), actual.ReturnPeriod);
        Assert.Equal(expected.GetProperty("fiscalYearStart").GetInt32(), actual.FiscalYearStart);
        Assert.Equal(OptionalString(expected, "buyerGstin"), actual.BuyerGstin);
        Assert.Equal(OptionalString(expected, "buyerStateCode"), actual.BuyerStateCode);
        Assert.Equal(expected.GetProperty("buyerRegType").GetString(), actual.BuyerRegType.ToString());
        Assert.Equal(expected.GetProperty("placeOfSupply").GetString(), actual.PlaceOfSupply);
        Assert.Equal(expected.GetProperty("isInterstate").GetBoolean(), actual.IsInterstate);
        Assert.Equal(expected.GetProperty("reverseCharge").GetBoolean(), actual.ReverseCharge);
        Assert.Equal(expected.GetProperty("lineNumber").GetInt32(), actual.LineNumber);
        Assert.Equal(expected.GetProperty("supplyClass").GetString(), actual.SupplyClass.ToString());
        Assert.Equal(expected.GetProperty("needsClassReview").GetBoolean(), actual.NeedsClassReview);
        Assert.Equal(OptionalString(expected, "hsnSac"), actual.HsnSac);
        Assert.Equal(expected.GetProperty("uqc").GetString(), actual.Uqc);
        Assert.Equal(expected.GetProperty("quantity").GetDecimal(), actual.Quantity);
        Assert.Equal(expected.GetProperty("ratePercent").GetDecimal(), actual.RatePercent);
        Assert.Equal(expected.GetProperty("taxableValue").GetDecimal(), actual.TaxableValue);
        Assert.Equal(expected.GetProperty("igst").GetDecimal(), actual.Igst);
        Assert.Equal(expected.GetProperty("cgst").GetDecimal(), actual.Cgst);
        Assert.Equal(expected.GetProperty("sgstUtgst").GetDecimal(), actual.SgstUtgst);
        Assert.Equal(expected.GetProperty("cess").GetDecimal(), actual.Cess);
        Assert.Equal(expected.GetProperty("isUnionTerritoryTax").GetBoolean(), actual.IsUnionTerritoryTax);
        Assert.Equal(expected.GetProperty("invoiceValue").GetDecimal(), actual.InvoiceValue);
        Assert.Equal(expected.GetProperty("snapshotVersion").GetInt32(), actual.SnapshotVersion);
    }

    private static JsonDocument LoadContract(string fileName) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Contracts", fileName)));

    private static InvoiceSellerProfile ParseProfile(JsonElement element)
    {
        var seller = element.GetProperty("seller");
        var rawBand = OptionalString(element, "turnoverBand");
        return new InvoiceSellerProfile(
            new InvoiceSeller(
                seller.GetProperty("legalName").GetString()!,
                seller.GetProperty("tradeName").GetString()!,
                seller.GetProperty("address").GetString()!,
                seller.GetProperty("stateCode").GetString()!,
                seller.GetProperty("stateName").GetString()!,
                OptionalString(seller, "gstin"),
                Enum.Parse<TaxRegime>(seller.GetProperty("taxRegime").GetString()!)),
            Enum.Parse<EInvoiceStatus>(element.GetProperty("eInvoiceStatus").GetString()!),
            element.GetProperty("seriesCode").GetString()!,
            rawBand is null ? null : Enum.Parse<AggregateTurnoverBand>(rawBand));
    }

    private static Customer? ParseCustomer(Guid shopId, JsonElement element) =>
        element.ValueKind == JsonValueKind.Null
            ? null
            : Customer.Create(
                shopId,
                element.GetProperty("name").GetString()!,
                element.GetProperty("phone").GetString()!,
                OptionalString(element, "address"),
                gstin: OptionalString(element, "gstin"),
                stateCode: OptionalString(element, "stateCode"));

    private static SaleLineInput ParseLine(Guid shopId, JsonElement line)
    {
        var isService = line.GetProperty("lineType").GetString() == "service";
        var quantity = line.GetProperty("quantity").GetDecimal();
        var unitPrice = line.GetProperty("unitPrice").GetDecimal();
        var discount = line.GetProperty("discountAmount").GetDecimal();
        return new SaleLineInput(
            shopId,
            isService ? SaleLineType.Service : SaleLineType.Goods,
            isService ? null : Guid.NewGuid(),
            isService ? null : Guid.NewGuid(),
            isService ? Guid.NewGuid() : null,
            line.GetProperty("description").GetString()!,
            "CODE",
            quantity,
            CostPrice: 0m,
            unitPrice,
            Mrp: unitPrice,
            line.GetProperty("taxRatePercent").GetDecimal(),
            IsPriceIncludingTax: false,
            HasPriceMismatch: false,
            PreTaxAmountBeforeDiscount: quantity * unitPrice,
            ItemDiscountAmount: discount,
            TaxableAmount: line.GetProperty("taxableAmount").GetDecimal(),
            TaxAmount: line.GetProperty("taxAmount").GetDecimal(),
            TotalAmount: line.GetProperty("lineTotal").GetDecimal(),
            HsnCode: OptionalString(line, "hsn"));
    }

    private static string? OptionalString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
