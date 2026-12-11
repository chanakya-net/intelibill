using System.Text.Json.Serialization;
using ErrorOr;
using Intelibill.Application.Common.Normalization;
using Errors = Intelibill.Application.Common.Errors.Errors;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

/// <summary>The particulars on an issued receipt that cannot be recovered from its lease and priced sale lines.</summary>
public sealed record FrozenOfflineReceipt(InvoiceBuyer Buyer, IReadOnlyList<FrozenOfflineReceiptLine> Lines)
{
    [JsonIgnore]
    internal bool IsStorable =>
        (Buyer is null || (StorableText.IsStorable(Buyer.Name)
            && StorableText.IsStorable(Buyer.Phone)
            && StorableText.IsStorable(Buyer.Address)
            && StorableText.IsStorable(Buyer.Gstin)
            && StorableText.IsStorable(Buyer.StateCode)
            && StorableText.IsStorable(Buyer.StateName)))
        && (Lines?.All(line => line is null || StorableText.IsStorable(line.Uom)) ?? true);

    internal ErrorOr<IssuedInvoiceSnapshot> BuildDocument(
        InvoiceSellerProfile profile,
        InvoiceLease? lease,
        FiscalYear fiscalYear,
        Sale sale)
    {
        if (lease?.SellerProfile?.Seller.TaxRegime != TaxRegime.Unregistered)
        {
            return Errors.Invoice.TaxProfileRequired;
        }

        if (!HasValidBuyer())
        {
            return Errors.Invoice.BuyerDetailsRequired;
        }

        if (Lines is null || Lines.Count != sale.Items.Count
            || Lines.Any(line => line is null || string.IsNullOrWhiteSpace(line.Uom) || line.Uom.Length > 16
                || !Enum.IsDefined(line.SupplyClass)))
        {
            return Errors.Invoice.AmountsDoNotReconcile;
        }

        var units = new Dictionary<Guid, string>();
        for (var index = 0; index < Lines.Count; index++)
        {
            var item = sale.Items[index];
            var line = Lines[index];
            if (item.HsnCode is not null)
            {
                return Errors.Invoice.AmountsDoNotReconcile;
            }

            if (item.ItemId is { } itemId)
            {
                units[itemId] = line.Uom;
            }
        }

        return InvoiceDocumentBuilder.Build(new InvoiceIssueContext(
            profile, null, null, sale.SoldAt, fiscalYear, units, sale.BusinessDate, FrozenBuyer: Buyer), sale);
    }

    private bool HasValidBuyer()
    {
        if (Buyer is null || (Buyer.Gstin is not null && !Gstin.IsValid(Buyer.Gstin)))
        {
            return false;
        }

        var state = GstStateCodes.Find(Buyer.StateCode);
        return state?.Code == Buyer.StateCode && state?.Name == Buyer.StateName;
    }
}

public sealed record FrozenOfflineReceiptLine(string Uom, GstSupplyClass SupplyClass);
