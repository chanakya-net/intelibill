using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.CreditNotes;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Unit.Tests.Features.Sales.Services.CreditNotes;

public sealed partial class CreditNoteDocumentBuilderTests
{
    private static CreditNoteIssueContext Context(string number) =>
        new("CN", number, ReturnAt, ReturnDate, FiscalYear.ForDate(ReturnAt));

#pragma warning disable IB1004 // Keep existing fixture arguments and test data bindings.
    private static (Sale Sale, SaleReturn SaleReturn) CreateSingleLineFixture(
        string invoiceNumber,
        InvoiceSeller seller,
        InvoiceBuyer buyer,
        string posCode,
        string posName,
        bool isInterstate,
        decimal approvedRefund,
        decimal taxable,
        decimal tax,
        decimal nonTax = 0m,
        int snapshotVersion = IssuedInvoiceSnapshot.CurrentVersion,
        bool includeSaleItemIdOnInvoiceLine = true,
        string invoiceHsn = "7323",
        string invoiceUom = "NOS")
    {
        var (rate, item, saleTotal) = CreateSingleLineSale(seller);
        var saleTax = seller.TaxRegime == TaxRegime.Regular ? 18m : 0m;
        var sale = TestSales.Create(
            ShopId, invoiceNumber, null, buyer.Name, buyer.Phone, PaymentMethod.Cash, InvoiceAt,
            saleTotal, 0m, saleTotal, saleTax, [item]);

        var invComponents = CreateInvoiceTaxComponents(seller, posCode, isInterstate);
        var docType = seller.TaxRegime == TaxRegime.Regular
            ? InvoiceDocumentType.TaxInvoice
            : InvoiceDocumentType.BillOfSupply;
        var inv = new IssuedInvoiceSnapshot(
            snapshotVersion,
            docType,
            InvoiceAt,
            InvoiceDate,
            2026,
            "A",
            invoiceNumber,
            seller,
            buyer,
            posCode,
            posName,
            isInterstate,
            false,
            [
                new InvoiceDocumentLine(
                    1,
                    "Steel Bottle",
                    invoiceHsn,
                    invoiceUom,
                    1m,
                    100m,
                    0m,
                    100m,
                    rate,
                    seller.TaxRegime != TaxRegime.Regular,
                    invComponents,
                    saleTotal,
                    seller.TaxRegime == TaxRegime.Regular ? GstSupplyClass.Taxable : GstSupplyClass.Exempt,
                    includeSaleItemIdOnInvoiceLine ? Line1SaleItemId : null),
            ],
            new InvoiceDocumentTotals(
                seller.TaxRegime == TaxRegime.Regular ? 100m : 0m,
                seller.TaxRegime == TaxRegime.Regular ? 0m : 100m,
                invComponents,
                saleTax,
                0m,
                saleTotal),
            [],
            default(InvoiceSignatureMode),
            InvoiceDocumentBuilder.TaxCalculation);
        sale.AttachInvoiceDocument(inv, GstReturnMonth.Of(InvoiceDate));

        var maxRefund = Math.Max(saleTotal, approvedRefund);
        var lineTaxable = taxable + nonTax;
        var saleReturn = CreateApprovedReturn(approvedRefund, tax, rate, sale, maxRefund, lineTaxable);
        var accounting = ReturnAccountingSnapshot.Create(
            "proportional-line-tax/1",
            [new ReturnLineAccounting(Line1SaleItemId, taxable, tax, nonTax)],
            [new ReturnSettlementInput(ReturnSettlementKind.ExternalRefund, approvedRefund)]).Value;
        Assert.False(saleReturn.PostAccounting(accounting).IsError);

        return (sale, saleReturn);
    }
#pragma warning restore IB1004

    private static (decimal rate, SaleItem item, decimal saleTotal) CreateSingleLineSale(InvoiceSeller seller)
    {
        var rate = seller.TaxRegime == TaxRegime.Regular ? 18m : 0m;
        var item = WithId(
            SaleItem.CreateGoods(
                ShopId, Guid.NewGuid(), Guid.NewGuid(), "Steel Bottle", "BOTTLE",
                1m, 60m, 100m, 120m, rate, false, false, hsnCode: "9999"),
            Line1SaleItemId);
        var saleTotal = seller.TaxRegime == TaxRegime.Regular ? 118m : 100m;
        return (rate, item, saleTotal);
    }

    private static List<InvoiceTaxComponent> CreateInvoiceTaxComponents(
        InvoiceSeller seller,
        string posCode,
        bool isInterstate)
    {
        var invComponents = seller.TaxRegime != TaxRegime.Regular
            ? new List<InvoiceTaxComponent>()
            : isInterstate
                ? [new InvoiceTaxComponent(TaxComponentKind.Igst, 18m, 100m, 18m)]
                : [
                    new InvoiceTaxComponent(TaxComponentKind.Cgst, 9m, 100m, 9m),
                    new InvoiceTaxComponent(posCode == "04" ? TaxComponentKind.Utgst : TaxComponentKind.Sgst, 9m, 100m, 9m),
                ];
        return invComponents;
    }

    private static SaleReturn CreateApprovedReturn(
        decimal approvedRefund,
        decimal tax,
        decimal rate,
        Sale sale,
        decimal maxRefund,
        decimal lineTaxable)
    {
        var saleReturnOrError = SaleReturn.Record(
            ShopId, sale.Id, "RET-20261110-0001", ReturnAt, new BusinessDay(ReturnDate, BusinessTimeZones.DefaultId), ActorId,
            null, approvedRefund, 0m, approvedRefund, ReturnPayoutDestination.Refund, lineTaxable, tax, null, null,
            [new SaleReturnLineInput(
                ShopId,
                Line1SaleItemId,
                1m,
                SaleReturnCondition.Restockable,
                60m,
                100m,
                rate,
                false,
                maxRefund,
                approvedRefund,
                lineTaxable,
                tax,
                "Partial or adjusted refund")]);
        Assert.False(saleReturnOrError.IsError, saleReturnOrError.IsError ? saleReturnOrError.FirstError.Code : null);
        var saleReturn = saleReturnOrError.Value;
        return saleReturn;
    }

    private static SaleItem WithId(SaleItem item, Guid id)
    {
        typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!.SetValue(item, id);
        return item;
    }

    private static void AssertMatchesGolden(string fileName, IssuedCreditNoteSnapshot actual)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Features", "Sales", "Services", "CreditNotes", "Golden", fileName);
        var expectedJson = File.ReadAllText(path);
        var actualJson = JsonSerializer.Serialize(actual, GoldenJsonOptions);

        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expectedJson), JsonNode.Parse(actualJson)),
            $"Snapshot did not match golden {fileName}.\nActual:\n{actualJson}");
    }
}
