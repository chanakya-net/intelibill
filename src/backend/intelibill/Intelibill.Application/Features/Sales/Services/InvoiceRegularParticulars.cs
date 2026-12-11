using ErrorOr;
using Intelibill.Application.Common.Errors;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>Checks statutory particulars required on documents issued by a Regular GST seller.</summary>
public static class InvoiceRegularParticulars
{
#pragma warning disable CA1062 // An explicit null guard on buyer and profile and sale would change exception behavior.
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
            {
                return Errors.Invoice.BuyerDetailsRequired;
            }
        }
        else if (isInvoice && sale.Items.Sum(line => line.TaxableAmount) >= InvoiceDocumentBuilder.UnregisteredBuyerDetailsThreshold)
        {
            // Rule 46(e): an unregistered recipient's name, address and state at ₹50,000 or more.
            if (string.IsNullOrWhiteSpace(buyer.Name) || string.IsNullOrWhiteSpace(buyer.Address) || buyer.StateCode is null)
            {
                return Errors.Invoice.BuyerDetailsRequired;
            }
        }

        // Every Regular line except NonGst requires a valid HSN/SAC meeting the turnover band's minimum digits.
        var minimumDigits = HsnDigitRule.MinimumDigits(profile.TurnoverBand, profile.EInvoiceStatus);
        var missingHsn = new List<AffectedSaleLine>();
        var items = sale.Items.ToList();
        for (var i = 0; i < items.Count; i++)
        {
            var line = items[i];
            if (InvoiceSupplyClassRules.ResolveFor(line, supplyClasses) == GstSupplyClass.NonGst)
            {
                continue;
            }

            if (!HsnCode.HasAtLeastDigits(line.HsnCode, minimumDigits))
            {
                missingHsn.Add(new AffectedSaleLine(i + 1, line.LineName, line.LineCode));
            }
        }

        if (missingHsn.Count > 0)
        {
            return Errors.Invoice.HsnRequired.WithAffectedLines(missingHsn);
        }

        return Result.Success;
    }
#pragma warning restore CA1062
}
