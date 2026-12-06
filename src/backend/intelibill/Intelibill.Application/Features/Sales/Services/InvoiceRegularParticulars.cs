using ErrorOr;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>Checks statutory particulars required on documents issued by a Regular GST seller.</summary>
public static class InvoiceRegularParticulars
{
    public static ErrorOr<Success> Check(
        InvoiceSellerProfile profile,
        InvoiceDocumentType documentType,
        InvoiceBuyer buyer,
        Sale sale,
        IReadOnlyDictionary<Guid, GstSupplyClass>? supplyClasses)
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

        // Every Regular line except NonGst requires a valid HSN/SAC meeting the turnover band's minimum digits.
        var minimumDigits = HsnDigitRule.MinimumDigits(profile.TurnoverBand, profile.EInvoiceStatus);
        foreach (var line in sale.Items)
        {
            if (InvoiceSupplyClassRules.ResolveFor(line, supplyClasses) == GstSupplyClass.NonGst)
                continue;

            if (!HsnCode.HasAtLeastDigits(line.HsnCode, minimumDigits))
                return Errors.Invoice.HsnRequired;
        }

        return Result.Success;
    }
}
