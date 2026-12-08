using System.Globalization;
using System.Text;
using System.Xml.Linq;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales.DTOs;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;
using Intelibill.Infrastructure.Services.Exports.Streaming;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class TallyExportXml(IAccountingVoucherValidator validator, TallyExportTracking tracking)
{
    private const string MasterKind = "Master";
    private const string VoucherKind = "Voucher";

    internal async Task<ErrorOr<TallyRenderResult>> RenderAsync(
        TallyRenderRequest request,
        TallyPreparedExport source,
        CancellationToken ct)
    {
        var prepared = await PrepareAsync(request, source, ct);
        if (prepared.IsError)
        {
            return prepared.Errors;
        }

        var (selectedMasters, selectedVouchers, items) = prepared.Value;
        using var buffer = new MemoryStream();
        var metadata = TallyExportStreamWriter.WritePayloadStream(
            request, source.Ledgers, selectedMasters, selectedVouchers, buffer, ct);
        var file = new TallyExportFile(
            buffer.ToArray(),
            metadata.ContentType,
            metadata.FileName,
            metadata.MasterCount,
            metadata.VoucherCount,
            metadata.AlterCount,
            metadata.CancelCount,
            metadata.BatchId);
        return new TallyRenderResult(file, items);
    }

    internal async Task<ErrorOr<TallyStreamRenderResult>> WriteToStreamAsync(
        TallyRenderRequest request,
        TallyPreparedExport source,
        Stream destination,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var prepared = await PrepareAsync(request, source, ct);
        if (prepared.IsError)
        {
            return prepared.Errors;
        }

        var (selectedMasters, selectedVouchers, items) = prepared.Value;
        var metadata = TallyExportStreamWriter.WritePayloadStream(
            request, source.Ledgers, selectedMasters, selectedVouchers, destination, ct);
        return new TallyStreamRenderResult(metadata, items);
    }

    private async Task<ErrorOr<(List<TallyXmlRecord> Masters, List<TallyXmlRecord> Vouchers, TallyExportItem[] Items)>> PrepareAsync(
        TallyRenderRequest request,
        TallyPreparedExport source,
        CancellationToken ct)
    {
        if (source.Ledgers.Errors.Count > 0)
        {
            return source.Ledgers.Errors.ToList();
        }

        if (source.Vouchers.Count != source.Vouchers.Select(voucher => voucher.RemoteId).Distinct(StringComparer.Ordinal).Count())
        {
            return Errors.Export.VoucherInvalid("Tally", "more than one voucher has the same remote id");
        }

        var validated = RenderVouchers(source, ct);
        if (validated.IsError)
        {
            return validated.Errors;
        }

        var masters = request.Scope == TallyExportScope.Vouchers ? [] : RenderMasters(source);
        var vouchers = request.Scope == TallyExportScope.Masters ? [] : validated.Value;
        var previous = await ReadTrackingAsync(request, source, masters, vouchers, ct);
        if (previous.IsError)
        {
            return previous.Errors;
        }

        var selectedMasters = SelectMasters(masters, previous.Value.Masters, request.Mode);
        var selectedVouchers = request.Scope == TallyExportScope.Masters
            ? []
            : SelectVouchers(vouchers, previous.Value.Vouchers, previous.Value.Voided, request.Mode);
        var rowCount = selectedMasters.Count + selectedVouchers.Sum(voucher => 1L + voucher.Element.Descendants().Count(element =>
            element.Name.LocalName.EndsWith(".LIST", StringComparison.Ordinal)));
        if (rowCount > ExportReadLimits.FileRows)
        {
            return Errors.Export.RowLimitExceeded(ExportReadLimits.FileRows, rowCount, "tally", "xml");
        }

        var items = request.BatchId is { } batch
            ? selectedMasters.Concat(selectedVouchers).Select(row => ToExportItem(request.ShopId, batch, row)).ToArray()
            : [];
        return (selectedMasters, selectedVouchers, items);
    }

    private async Task<ErrorOr<TallyPreviousExport>> ReadTrackingAsync(
        TallyRenderRequest request,
        TallyPreparedExport source,
        List<TallyXmlRecord> masters,
        List<TallyXmlRecord> vouchers,
        CancellationToken ct)
    {
        if (request.BatchId is null)
        {
            return new TallyPreviousExport([], [], source.VoidedVouchers);
        }

        var company = CompanyKey(source.Ledgers);
        var voided = new HashSet<string>(source.VoidedVouchers, StringComparer.Ordinal);
        if (request.Scope != TallyExportScope.Masters && !source.IncludesInventory)
        {
            var obsolete = await tracking.ReadStockOnlyIdsAsync(request, company, (int)ExportReadLimits.SourceRows, ct);
            if (obsolete.Count > ExportReadLimits.SourceRows)
            {
                return Errors.Export.ReadLimitExceeded(ExportReadLimits.SourceRows, obsolete.Count, "tally", "xml");
            }
            voided.UnionWith(obsolete);
        }

        var masterIds = masters.Select(item => item.Id).ToArray();
        var previousMasters = await tracking.LatestAsync(request.ShopId, company, MasterKind, masterIds, ct);
        var ids = request.Scope == TallyExportScope.Masters
            ? new HashSet<string>(StringComparer.Ordinal)
            : vouchers.Select(item => item.Id).Concat(voided).ToHashSet(StringComparer.Ordinal);
        var previousVouchers = await tracking.LatestAsync(request.ShopId, company, VoucherKind, ids, ct);
        return new TallyPreviousExport(previousMasters, previousVouchers, voided);
    }

    internal static string CompanyKey(TallyLedgerResolver ledgers) => ledgers.CompanyName.ToUpperInvariant();

    private ErrorOr<List<TallyXmlRecord>> RenderVouchers(TallyPreparedExport source, CancellationToken ct)
    {
        var rendered = new List<TallyXmlRecord>(source.Vouchers.Count);
        var ordered = source.Vouchers.OrderBy(row => row.Date)
            .ThenBy(PostingOrder)
            .ThenBy(row => row.Number, StringComparer.Ordinal)
            .ThenBy(row => row.RemoteId, StringComparer.Ordinal);
        foreach (var voucher in ordered)
        {
            ct.ThrowIfCancellationRequested();
            var result = validator.Validate(voucher);
            if (result.IsError)
            {
                return result.Errors;
            }

            if (!VoucherTextIsXml(voucher))
            {
                return Errors.Export.VoucherInvalid(
                    voucher.Number, "a document reference or narration contains unsupported XML characters");
            }

            var xml = voucher.Inventory.Count == 0
                ? TallyVoucherXmlWriter.ToXml(voucher)
                : TallyInventoryVoucherXmlWriter.ToXml(voucher, source.Ledgers.DefaultGodownName);
            var type = source.Ledgers.VoucherType(voucher.Type);
            xml.SetAttributeValue("VCHTYPE", type);
            xml.SetElementValue("VOUCHERTYPENAME", type);
            xml.SetElementValue("GUID", voucher.RemoteId);
            var stockOnly = voucher.Inventory.Count > 0 && voucher.Lines.Count == 0;
            var record = XmlRecord(VoucherKind, voucher.RemoteId, xml, voucher.Number, type, voucher.Date);
            rendered.Add(record with { IsStockOnly = stockOnly });
        }

        return rendered;
    }

    private static int PostingOrder(AccountingVoucher voucher) => voucher.Type switch
    {
        "Sales" or "Purchase" => 0,
        "Credit Note" or "Debit Note" => 1,
        "Receipt" or "Payment" => 2,
        _ => 3,
    };

    private static bool VoucherTextIsXml(AccountingVoucher voucher) =>
        TallyProfileRules.IsXmlText(voucher.Number)
        && TallyProfileRules.IsXmlText(voucher.Reference)
        && (voucher.Narration is null || TallyProfileRules.IsXmlText(voucher.Narration))
        && GstTextIsXml(voucher.Gst)
        && voucher.Lines.All(line => TallyProfileRules.IsXmlText(line.Ledger)
            && (line.Bill is null || TallyProfileRules.IsXmlText(line.Bill.Name))
            && line.Bills.All(bill => TallyProfileRules.IsXmlText(bill.Name)));

    private static bool GstTextIsXml(AccountingVoucherGst? gst) =>
        gst is null || new[] { gst.CompanyGstin, gst.CompanyState, gst.PartyName, gst.PartyGstin,
            gst.PartyState, gst.PlaceOfSupply, gst.PartyRegistrationType }.OfType<string>().All(TallyProfileRules.IsXmlText);

    private static List<TallyXmlRecord> RenderMasters(TallyPreparedExport source)
    {
        var ledgerMasters = TallyMasterXmlWriter.Masters(source.Ledgers.Masters);
        var stockMasters = TallyStockMasterXmlWriter.Messages(source.Stock).SelectMany(message => message.Elements());
        return ledgerMasters.Concat(stockMasters)
            .Select(element =>
            {
                var name = (string?)element.Attribute("NAME") ?? (string?)element.Element("NAME");
                var key = $"{element.Name.LocalName}:{name?.ToUpperInvariant()}";
                var id = TallyExportTracking.Hash(Encoding.UTF8.GetBytes(key));
                return XmlRecord(MasterKind, id, new XElement(element));
            })
            .DistinctBy(row => row.Id)
            .ToList();
    }

    private static List<TallyXmlRecord> SelectMasters(
        List<TallyXmlRecord> current,
        List<TallyExportItem> previous,
        TallyExportMode mode)
    {
        var known = previous.ToDictionary(row => row.RemoteId, StringComparer.Ordinal);
        var selected = new List<TallyXmlRecord>(current.Count);
        foreach (var row in current)
        {
            if (!known.TryGetValue(row.Id, out var prior))
            {
                selected.Add(row);
            }
            else if (mode == TallyExportMode.Full || !string.Equals(row.Hash, prior.ContentSha256, StringComparison.Ordinal))
            {
                selected.Add(SetAction(row, TallyExportAction.Alter));
            }
        }

        return selected;
    }

    private static List<TallyXmlRecord> SelectVouchers(
        List<TallyXmlRecord> current,
        List<TallyExportItem> previous,
        IReadOnlySet<string> voided,
        TallyExportMode mode)
    {
        var states = current.Select(row => new TallyVoucherState(row.Id, row.Hash, row.Number, row.Type, row.Date, row.Action)).ToList();
        var previousStates = previous.Select(row =>
            new TallyVoucherState(row.RemoteId, row.ContentSha256, row.VoucherNumber, row.VoucherType, row.VoucherDate,
                Enum.Parse<TallyExportAction>(row.Action))).ToList();
        var actions = TallyExportDiff.Build(states, previousStates, voided, mode);
        var output = current.Where(row => actions.ContainsKey(row.Id)).Select(row => SetAction(row, actions[row.Id])).ToList();
        output.AddRange(previous.Where(row => actions.GetValueOrDefault(row.RemoteId) == TallyExportAction.Cancel)
            .OrderBy(row => row.VoucherDate)
            .ThenBy(row => row.RemoteId, StringComparer.Ordinal)
            .Select(Cancel));
        return output;
    }

    private static TallyXmlRecord Cancel(TallyExportItem prior)
    {
        var element = new XElement(
            "VOUCHER",
            new XAttribute("REMOTEID", prior.RemoteId),
            new XAttribute("VCHTYPE", prior.VoucherType),
            new XAttribute("ACTION", "Cancel"),
            new XElement("DATE", prior.VoucherDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
            new XElement("VOUCHERTYPENAME", prior.VoucherType),
            new XElement("VOUCHERNUMBER", prior.VoucherNumber),
            new XElement("GUID", prior.RemoteId));
        return new TallyXmlRecord(
            VoucherKind, prior.RemoteId, prior.ContentSha256, prior.VoucherNumber, prior.VoucherType, prior.VoucherDate,
            TallyExportAction.Cancel, element)
        {
            IsStockOnly = prior.IsStockOnly,
        };
    }

    private static TallyXmlRecord SetAction(TallyXmlRecord row, TallyExportAction action)
    {
        row.Element.SetAttributeValue("ACTION", action.ToString());
        return row with { Action = action };
    }

    private static TallyXmlRecord XmlRecord(
        string kind,
        string id,
        XElement element,
        string number = "",
        string type = "",
        DateOnly date = default)
    {
        var mark = element.Attribute("ACTION");
        mark?.Remove();
        var hash = TallyExportTracking.Hash(Encoding.UTF8.GetBytes(element.ToString(SaveOptions.DisableFormatting)));
        element.SetAttributeValue("ACTION", TallyExportAction.Create.ToString());
        return new(kind, id, hash, number, type, date, TallyExportAction.Create, element);
    }

    private static TallyExportItem ToExportItem(Guid shopId, Guid batchId, TallyXmlRecord row) =>
        new()
        {
            ShopId = shopId,
            BatchId = batchId,
            RecordKind = row.Kind,
            RemoteId = row.Id,
            Action = row.Action.ToString(),
            ContentSha256 = row.Hash,
            VoucherNumber = row.Number,
            VoucherType = row.Type,
            VoucherDate = row.Date,
            IsStockOnly = row.IsStockOnly,
        };
}

internal sealed record TallyXmlRecord(
    string Kind, string Id, string Hash, string Number, string Type, DateOnly Date, TallyExportAction Action, XElement Element)
{
    public bool IsStockOnly { get; init; }
}

internal sealed record TallyPreviousExport(
    List<TallyExportItem> Masters, List<TallyExportItem> Vouchers, IReadOnlySet<string> Voided);

internal sealed record TallyRenderRequest(
    Guid ShopId, DateOnly From, DateOnly To, TallyExportScope Scope, TallyExportMode Mode, DateTimeOffset Now, Guid? BatchId);

internal sealed record TallyRenderResult(TallyExportFile File, IReadOnlyCollection<TallyExportItem> Items);
