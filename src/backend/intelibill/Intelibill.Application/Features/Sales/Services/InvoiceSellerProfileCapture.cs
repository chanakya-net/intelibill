using ErrorOr;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services;

/// <summary>Captures a shop's seller identity and invoicing capability at the moment of issue or lease reservation.</summary>
public static class InvoiceSellerProfileCapture
{
#pragma warning disable CA1062 // An explicit null guard on shop would change exception behavior.
    /// <summary>The shop's identity and capability as it stands now, or why it cannot issue documents.</summary>
    public static ErrorOr<InvoiceSellerProfile> Capture(Shop shop, AggregateTurnoverBand? turnoverBand = null)
    {
        if (shop.TaxRegime == TaxRegime.NotDeclared || GstStateCodes.Find(shop.StateCode) is not { } state)
        {
            return Errors.Invoice.TaxProfileRequired;
        }

        string? gstin = null;
        if (shop.TaxRegime is TaxRegime.Regular or TaxRegime.Composition)
        {
            gstin = Gstin.Normalize(shop.GstNumber);
            if (!Gstin.IsValid(gstin) || !string.Equals(Gstin.StateCodeOf(gstin!), state.Code, StringComparison.Ordinal))
            {
                return Errors.Invoice.SellerGstinInvalid;
            }
        }

        if (shop.TaxRegime == TaxRegime.Regular)
        {
            if (shop.EInvoiceStatus == EInvoiceStatus.Required)
            {
                return Errors.Invoice.EInvoiceUnsupported;
            }

            if (shop.EInvoiceStatus == EInvoiceStatus.NotAttested)
            {
                return Errors.Invoice.TaxProfileRequired;
            }
        }

        var address = string.Join(
            ", ",
            new[] { shop.Address, shop.City, $"{state.Name} {shop.Pincode}".Trim() }
                .Where(part => !string.IsNullOrWhiteSpace(part)));
        var seller = new InvoiceSeller(
            shop.LegalName ?? shop.Name,
            shop.Name,
            address,
            state.Code,
            state.Name,
            gstin,
            shop.TaxRegime);

        var capturedBand = shop.TaxRegime == TaxRegime.Regular ? turnoverBand : null;
        return new InvoiceSellerProfile(seller, shop.EInvoiceStatus, shop.InvoiceSeriesCode, capturedBand);
    }
#pragma warning restore CA1062
}
