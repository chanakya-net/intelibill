using System.Xml.Linq;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Common;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyMasterXmlWriter
{
    private static readonly HashSet<string> StandardGroups =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "Primary", "Bank Accounts", "Bank OD A/c", "Branch / Divisions", "Capital Account", "Cash-in-Hand",
        "Current Assets", "Current Liabilities", "Deposits (Asset)", "Direct Expenses", "Direct Incomes",
        "Duties & Taxes", "Fixed Assets", "Indirect Expenses", "Indirect Incomes", "Investments", "Loans & Advances (Asset)",
        "Loans (Liability)", "Misc. Expenses (ASSET)", "Provisions", "Purchase Accounts", "Reserves & Surplus",
        "Sales Accounts", "Secured Loans", "Stock-in-Hand", "Sundry Creditors", "Sundry Debtors", "Suspense A/c", "Unsecured Loans",
    ];

    internal static IEnumerable<XElement> Masters(IReadOnlyCollection<TallyLedgerMaster> ledgers)
    {
        var groups = ledgers.Where(ledger => !StandardGroups.Contains(ledger.Group))
            .GroupBy(ledger => ledger.Group, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key, StringComparer.Ordinal);

        foreach (var group in groups)
        {
            var parents = group.Select(ledger => ledger.DefaultGroup).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            yield return Group(group.Key, parents is [string parent] && StandardGroups.Contains(parent) ? parent : "Primary");
        }

        foreach (var ledger in ledgers.OrderBy(ledger => ledger.Name, StringComparer.Ordinal))
        {
            yield return Ledger(ledger);
        }
    }

    internal static XElement Ledger(TallyLedgerMaster master)
    {
        var ledger = new XElement(
            "LEDGER",
            new XAttribute("NAME", master.Name),
            new XAttribute("ACTION", "Create"),
            new XElement("NAME.LIST", new XAttribute("TYPE", "String"), new XElement("NAME", master.Name)),
            new XElement("PARENT", master.Group),
            new XElement("ISBILLWISEON", master.IsParty ? "Yes" : "No"));

        if (master.DutyHead is { } head)
        {
            ledger.Add(new XElement("TAXTYPE", "GST"), new XElement("GSTDUTYHEAD", head));
            if (master.TaxRate is { } rate)
            {
                ledger.Add(new XElement("RATEOFTAXCALCULATION", rate));
            }
        }

        if (master.PartyKind is not null)
        {
            AddPartyTax(ledger, master);
        }

        return ledger;
    }

    private static XElement Group(string name, string parent) =>
        new(
            "GROUP",
            new XAttribute("NAME", name),
            new XAttribute("ACTION", "Create"),
            new XElement("NAME.LIST", new XAttribute("TYPE", "String"), new XElement("NAME", name)),
            new XElement("PARENT", parent));

    private static void AddPartyTax(XElement ledger, TallyLedgerMaster master)
    {
        var state = GstStateCodes.Find(master.StateCode)?.Name;
        var registration = master.Registration switch
        {
            "Regular" => "Regular",
            "Composition" => "Composition",
            "Overseas" => "Overseas",
            "Sez" or "SEZ" => "Special Economic Zone",
            "Consumer" => "Consumer",
            _ => master.Gstin is null ? "Unregistered" : "Regular",
        };

        ledger.Add(new XElement("GSTREGISTRATIONTYPE", registration));
        if (master.Gstin is { } gstin)
        {
            ledger.Add(new XElement("PARTYGSTIN", gstin));
        }

        if (state is not null)
        {
            ledger.Add(new XElement("LEDSTATENAME", state));
            ledger.Add(new XElement("COUNTRYOFRESIDENCE", "India"));
        }
    }
}
