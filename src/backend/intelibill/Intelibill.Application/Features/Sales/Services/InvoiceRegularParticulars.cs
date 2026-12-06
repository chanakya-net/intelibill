using ErrorOr;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>Checks statutory particulars required on documents issued by a Regular GST seller.</summary>
public static class InvoiceRegularParticulars
{
    public static ErrorOr<Success> Check(
        EInvoiceStatus eInvoiceStatus,
        InvoiceDocumentType documentType,
        InvoiceBuyer buyer,
        Sale sale)
    {
        var isInvoice = documentType is InvoiceDocumentType.TaxInvoice or InvoiceDocumentType.InvoiceCumBillOfSupply;
        if (buyer.IsRegistered)
        {
            // Rule 46(d): a registered recipient's name, address and GSTIN.
            if (string.IsNullOrWhiteSpace(buyer.Name) || string.IsNullOrWhiteSpace(buyer.Address))
                return Errors.Invoice.BuyerDetailsRequired;
        }
        else if (isInvoice && sale.Items.Sum(line => line.TaxableAmount) >= InvoiceDocumentBuilder.UnregisteredBuyerDetailsThreshold)
        {
            // Rule 46(e): an unregistered recipient's name, address and state at ₹50,000 or more.
            if (string.IsNullOrWhiteSpace(buyer.Name) || string.IsNullOrWhiteSpace(buyer.Address) || buyer.StateCode is null)
                return Errors.Invoice.BuyerDetailsRequired;
        }

        // HSN digits (Notification 78/2020): turnover above the e-invoice threshold (an exempt
        // registration) needs six digits on every line; at or below it, four on B2B invoices.
        var minimumDigits = eInvoiceStatus == EInvoiceStatus.Exempt ? 6 : buyer.IsRegistered && isInvoice ? 4 : 0;
        if (minimumDigits > 0 && sale.Items.Any(line => !HasHsnDigits(line.HsnCode, minimumDigits)))
            return Errors.Invoice.HsnRequired;

        return Result.Success;
    }

    private static bool HasHsnDigits(string? code, int minimumDigits) =>
        code is { Length: 4 or 6 or 8 } && code.Length >= minimumDigits && code.All(char.IsAsciiDigit);
}
