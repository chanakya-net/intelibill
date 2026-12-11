using System.Globalization;
using System.Xml;
using ErrorOr;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Exports.Tally;

public static class TallyProfileRules
{
    public const string AccountsOnly = "AccountsOnly";
    public const string ItemInvoice = "ItemInvoice";
    public const string CashLedger = "CashLedger";
    public const string WalkInDebtor = "WalkInDebtor";
    public const string SingleSalesLedger = "Single";
    public const string ByRate = "ByRate";
    public const string DefaultGodown = "Main Location";

    private static readonly Dictionary<string, string> BuiltInVoucherTypes = new(StringComparer.Ordinal)
    {
        ["Sales"] = "Sales",
        ["CreditNote"] = "Credit Note",
        ["Purchase"] = "Purchase",
        ["DebitNote"] = "Debit Note",
        ["Receipt"] = "Receipt",
        ["Payment"] = "Payment",
        ["Contra"] = "Contra",
        ["Journal"] = "Journal",
        ["StockJournal"] = "Stock Journal",
    };

    public static Dictionary<string, string> ResolveVoucherTypes(IReadOnlyDictionary<string, string>? overrides)
    {
        var resolved = new Dictionary<string, string>(BuiltInVoucherTypes, StringComparer.Ordinal);
        if (overrides is null)
        {
            return resolved;
        }

        foreach (var (key, name) in overrides)
        {
            if (resolved.ContainsKey(key) && !string.IsNullOrWhiteSpace(name))
            {
                resolved[key] = name.Trim();
            }
        }

        return resolved;
    }

    public static bool IsName(string? name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.Trim().Length <= 100
        && !name.Any(char.IsControl)
        && !name.Contains("&#4;", StringComparison.Ordinal)
        && IsXmlText(name);

    public static bool IsXmlText(string text)
    {
        try
        {
            XmlConvert.VerifyXmlChars(text);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

#pragma warning disable CA1062 // An explicit null guard on profile would change exception behavior.
    public static ErrorOr<Success> Validate(TallyProfileUpdate profile)
    {
        if (profile.Version < 0
            || !IsName(profile.CompanyName)
            || !IsName(profile.DefaultGodownName)
            || profile.InvoiceMode is not (AccountsOnly or ItemInvoice)
            || profile.WalkInHandling is not (CashLedger or WalkInDebtor)
            || profile.SalesLedgerMode is not (SingleSalesLedger or ByRate))
        {
            return Errors.TallyExport.ProfileInvalid;
        }

        if (profile.VoucherTypeNames is { } types
            && types.Any(entry => !BuiltInVoucherTypes.ContainsKey(entry.Key)
                || (!string.IsNullOrWhiteSpace(entry.Value) && !IsName(entry.Value))))
        {
            return Errors.TallyExport.ProfileInvalid;
        }

        var resolved = ResolveVoucherTypes(profile.VoucherTypeNames);
        return resolved.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == resolved.Count
            ? Result.Success
            : Errors.TallyExport.ProfileInvalid;
    }
#pragma warning restore CA1062

    public static ErrorOr<List<TallyLedgerMappingDto>> NormalizeMappings(IReadOnlyList<TallyLedgerMappingDto>? mappings)
    {
        if (mappings is null || mappings.Count > 1_000)
        {
            return Errors.TallyExport.ProfileInvalid;
        }

        var roles = new HashSet<(string Role, string Qualifier)>();
        var names = new Dictionary<string, TallyLedgerMappingDto>(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<TallyLedgerMappingDto>(mappings.Count);
        foreach (var raw in mappings)
        {
            var result = NormalizeMapping(raw);
            if (result.IsError)
            {
                return result.Errors;
            }

            var entry = result.Value;
            if (!roles.Add((entry.Role, entry.Qualifier)))
            {
                return Errors.TallyExport.MappingRoleInvalid(entry.Role, entry.Qualifier);
            }

            if (!IsGroupRole(entry.Role)
                && !names.TryAdd(entry.LedgerName, entry)
                && !CanShareCash(entry, names[entry.LedgerName]))
            {
                return Errors.TallyExport.LedgerNameDuplicate(entry.LedgerName);
            }

            normalized.Add(entry);
        }

        return normalized.OrderBy(item => item.Role, StringComparer.Ordinal)
            .ThenBy(item => item.Qualifier, StringComparer.Ordinal)
            .ToList();
    }

    public static bool IsGroupRole(string role) => role is "CustomerGroup" or "SupplierGroup";

    private static ErrorOr<TallyLedgerMappingDto> NormalizeMapping(TallyLedgerMappingDto? raw)
    {
        if (raw is null)
        {
            return Errors.TallyExport.ProfileInvalid;
        }

        var role = raw.Role?.Trim() ?? "";
        var qualifier = FormatQualifier(role, raw.Qualifier?.Trim() ?? "");
        if (qualifier is null)
        {
            return Errors.TallyExport.MappingRoleInvalid(role, raw.Qualifier ?? "");
        }

        if (!IsName(raw.ParentGroup) || (!IsGroupRole(role) && !IsName(raw.LedgerName)))
        {
            return Errors.TallyExport.LedgerNameInvalid(raw.LedgerName ?? "");
        }

        return new TallyLedgerMappingDto(role, qualifier, raw.LedgerName?.Trim() ?? "", raw.ParentGroup.Trim());
    }

    private static string? FormatQualifier(string role, string qualifier) => role switch
    {
        "Sales" or "Purchase" => qualifier.Length == 0 ? "" : NormalizeRate(qualifier),
        "SalesExempt" => qualifier is "NilRated" or "Exempt" or "NonGst" ? qualifier : null,
        "OutputTax" or "InputTax" or "RcmInputTax" or "RcmOutputLiability" => NormalizeTaxHead(qualifier),
        "Bank" or "ExpenseCategory" => Guid.TryParse(qualifier, out var id) && id != Guid.Empty ? id.ToString("D") : null,
        "Cash" or "UpiClearing" or "CardClearing" or "ChequeClearing" or "BankTransferClearing" or "RoundOff"
            or "StoreCreditLiability" or "StoreCreditForfeited" or "StoreCreditVoidClearing" or "RefundClearing"
            or "SalesReturnAdjustments" or "ExpenseUnpaidSource" or "CashShortExcess" or "ManualCashCounter"
            or "WalkInDebtor" or "CustomerGroup" or "SupplierGroup" or "UnknownTender" => qualifier.Length == 0 ? "" : null,
        _ => null,
    };

    private static string? NormalizeTaxHead(string text)
    {
        var parts = text.Split(':');
        if (parts.Length != 2
            || parts[0] is not ("Cgst" or "Sgst" or "Utgst" or "Igst" or "Cess" or "Gst")
            || NormalizeRate(parts[1]) is not { } rate)
        {
            return null;
        }

        return $"{parts[0]}:{rate}";
    }

    public static string Rate(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string? NormalizeRate(string text) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate)
            && rate >= 0m && rate <= 100m && decimal.Round(rate, 4) == rate
            ? Rate(rate)
            : null;

    private static bool CanShareCash(TallyLedgerMappingDto first, TallyLedgerMappingDto second) =>
        (first.Role is "Cash" && second.Role is "ExpenseUnpaidSource"
            || second.Role is "Cash" && first.Role is "ExpenseUnpaidSource")
        && string.Equals(first.ParentGroup, second.ParentGroup, StringComparison.OrdinalIgnoreCase);

}
