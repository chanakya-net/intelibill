using System.Globalization;
using System.Text.Json;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;

public static class Gstr2bPortalAmendments
{
    public static bool IsAmendment(Gstr2bSection section) =>
        section is Gstr2bSection.B2ba or Gstr2bSection.Cdnra or Gstr2bSection.Isda;

#pragma warning disable CA1062 // An explicit null guard on groups would change exception behavior.
    public static IReadOnlyDictionary<Gstr2bAmendmentGroup, Gstr2bAmounts> ReadTaxDeltas(
        string rawStatement, IEnumerable<Gstr2bAmendmentGroup> groups)
    {
        try
        {
            using var json = JsonDocument.Parse(rawStatement, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var summary = Property(Gstr2bJsonParser.FindStatement(json.RootElement), "itcsumm");
            var result = new Dictionary<Gstr2bAmendmentGroup, Gstr2bAmounts>();
            foreach (var group in groups)
            {
                if (ReadGroup(summary, group) is { } amounts)
                {
                    result.Add(group, amounts);
                }
            }

            return result;
        }
        catch (Exception exception) when (exception is JsonException or Gstr2bJsonFieldException)
        {
            // Older imports can lack summary evidence. The caller surfaces each missing group.
            return new Dictionary<Gstr2bAmendmentGroup, Gstr2bAmounts>();
        }
    }
#pragma warning restore CA1062

    private static Gstr2bAmounts? ReadGroup(JsonElement summary, Gstr2bAmendmentGroup group)
    {
        var availability = group.Availability switch
        {
            Gstr2bItcAvailability.Available => Property(summary, "itcavl"),
            Gstr2bItcAvailability.NotAvailable => Property(summary, "itcunavl"),
            Gstr2bItcAvailability.Reversal => Property(summary, "itcrev"),
            _ => default,
        };
        var supply = Property(availability, group.ReverseCharge ? "revsup" : "nonrevsup");
        var reversal = Property(availability, "othersup");
        var (taxes, sign) = group.Section switch
        {
            Gstr2bSection.B2ba => (Property(supply, "b2ba"), 1),
            Gstr2bSection.Cdnra when group.IsCreditNote => (Property(reversal, group.ReverseCharge ? "cdnrarev" : "cdnra"), -1),
            Gstr2bSection.Cdnra => (Property(supply, "cdnra"), 1),
            Gstr2bSection.Isda when group.IsCreditNote => (Property(reversal, "isda"), -1),
            Gstr2bSection.Isda => (Property(Property(availability, "isdsup"), "isda"), 1),
            _ => (default, 1),
        };
        var igst = ReadTax(taxes, "igst");
        var cgst = ReadTax(taxes, "cgst");
        var sgst = ReadTax(taxes, "sgst");
        var cess = ReadTax(taxes, "cess");
        return igst.HasValue && cgst.HasValue && sgst.HasValue && cess.HasValue
            ? new Gstr2bAmounts(0m, sign * igst.Value, sign * cgst.Value, sign * sgst.Value, sign * cess.Value)
            : null;
    }

    private static JsonElement Property(JsonElement owner, string name) =>
        owner.ValueKind == JsonValueKind.Object && owner.TryGetProperty(name, out var value) ? value : default;

    private static decimal? ReadTax(JsonElement owner, string name)
    {
        var field = Property(owner, name);
        var parsed = field.ValueKind switch
        {
            JsonValueKind.Number when field.TryGetDecimal(out var number) => number,
            JsonValueKind.String when decimal.TryParse(field.GetString(), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number) => number,
            _ => (decimal?)null,
        };
        return parsed is { } tax && Math.Abs(tax) <= Gstr2bJsonFields.MaxAmount && decimal.Round(tax, 2) == tax ? tax : null;
    }
}

public readonly record struct Gstr2bAmendmentGroup(
    Gstr2bSection Section,
    Gstr2bItcAvailability Availability,
    bool ReverseCharge,
    bool IsCreditNote);
