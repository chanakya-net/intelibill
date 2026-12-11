using ErrorOr;

namespace Intelibill.Application.Features.Exports.Tally;

public sealed record TallyPartyName(string Kind, Guid PartyId, string LedgerName);

public sealed record TallyPartyDirectoryEntry(
    string Kind, Guid Id, string Name, string? Gstin, string? StateCode, string? Registration);

public sealed record TallyLedgerMaster(
    string Name,
    string Group,
    string? DutyHead = null,
    string? Gstin = null,
    string? StateCode = null,
    string? Registration = null,
    string? PartyKind = null,
    string? TaxRate = null,
    string? DefaultGroup = null)
{
    public bool IsParty => PartyKind is not null || Group is "Sundry Debtors" or "Sundry Creditors";
}

public sealed class TallyLedgerResolver
{
    private readonly TallyProfileDto _profile;
    private readonly Dictionary<(string Role, string Qualifier), TallyLedgerMappingDto> _mappings;
    private readonly Dictionary<(string Kind, Guid Id), string> _partyNames;
    private readonly Dictionary<string, (TallyLedgerMaster Master, string Identity)> _masters = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly Dictionary<string, string> _claimedNames = [with(StringComparer.OrdinalIgnoreCase)];
    private readonly HashSet<(string Kind, Guid Id)> _recordedParties;
    private readonly Dictionary<(string Kind, Guid Id), TallyPartyDirectoryEntry> _partyDirectory = [];
    private readonly List<TallyPartyName> _newParties = [];
    private readonly List<Error> _errors = [];

#pragma warning disable CA1062 // An explicit null guard on frozenNames and profile would change exception behavior.
    public TallyLedgerResolver(
        TallyProfileDto profile,
        IReadOnlyList<TallyPartyName> frozenNames,
        TallyExportScope scope = TallyExportScope.All)
    {
        _profile = profile;
        IsDiscoveringMasters = scope == TallyExportScope.Masters;
        _mappings = profile.Mappings.ToDictionary(mapping => (mapping.Role, mapping.Qualifier));
        _partyNames = frozenNames.ToDictionary(party => (party.Kind, party.PartyId), party => party.LedgerName);
        _recordedParties = _partyNames.Keys.ToHashSet();

        foreach (var party in frozenNames)
        {
            _claimedNames.TryAdd(party.LedgerName, PartyIdentity(party.Kind, party.PartyId));
        }

        foreach (var mapping in profile.Mappings.Where(mapping => !TallyProfileRules.IsGroupRole(mapping.Role)))
        {
            _claimedNames.TryAdd(mapping.LedgerName, LedgerIdentity(mapping.Role, mapping.Qualifier));
        }
    }
#pragma warning restore CA1062

    public bool IsDiscoveringMasters { get; }
    public string CompanyName => _profile.CompanyName ?? "";
    public string DefaultGodownName => _profile.DefaultGodownName;
    public bool UsesSalesByRate => _profile.SalesLedgerMode == TallyProfileRules.ByRate;
    public bool UsesWalkInDebtor => _profile.WalkInHandling == TallyProfileRules.WalkInDebtor;
    public IReadOnlyCollection<TallyLedgerMaster> Masters => _masters.Values.Select(value => value.Master).ToList();
    public IReadOnlyList<TallyPartyName> NewParties => _newParties;
    public IReadOnlyList<Error> Errors => _errors;

    public ErrorOr<string> UnresolvedTender(string record, string number) =>
        IsDiscoveringMasters
            ? string.Empty
            : global::Intelibill.Application.Common.Errors.Errors.TallyExport.TenderLedgerUnknown(record, number);

    public bool HasMaster(string name) => _masters.ContainsKey(name);

    public TallyLedgerMappingDto? Mapping(string role, string qualifier) => _mappings.GetValueOrDefault((role, qualifier));

#pragma warning disable CA1062 // An explicit null guard on qualifier would change exception behavior.
    public string Ledger(string role, string qualifier, string defaultName, string defaultGroup, string? dutyHead = null)
    {
        var mapping = Mapping(role, qualifier);
        if (mapping is null && role == "ExpenseUnpaidSource")
        {
            mapping = Mapping("Cash", "");
        }
        var identity = LedgerIdentity(role, qualifier);
        var name = mapping?.LedgerName ?? CleanDefaultName(defaultName, role);
        var group = mapping?.ParentGroup ?? defaultGroup;
        var rate = dutyHead is null ? null : qualifier.Split(':').LastOrDefault();
        AddMaster(new TallyLedgerMaster(name, group, dutyHead, TaxRate: rate, DefaultGroup: defaultGroup), identity);
        return name;
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on parties would change exception behavior.
    public void SeedPartyDirectory(IReadOnlyList<TallyPartyDirectoryEntry> parties)
    {
        foreach (var party in parties)
        {
            _partyDirectory.Add((party.Kind, party.Id), party);
            AssignPartyName(party.Kind, party.Id, party.Name);
        }
    }
#pragma warning restore CA1062

    public void AddPartyMasters()
    {
        foreach (var party in _partyDirectory.Values)
        {
            Party(party.Kind, party.Id, party.Name, party.Gstin, party.StateCode, party.Registration);
        }
    }

    public string Party(string kind, Guid id, string name, string? gstin = null, string? stateCode = null, string? registration = null)
    {
        if (_partyDirectory.TryGetValue((kind, id), out var actual))
        {
            name = actual.Name;
            gstin = actual.Gstin;
            stateCode = actual.StateCode;
            registration = actual.Registration;
        }

        var ledgerName = AssignPartyName(kind, id, name);
        if (_recordedParties.Add((kind, id)))
        {
            _newParties.Add(new TallyPartyName(kind, id, ledgerName));
        }

        var group = kind == "Supplier" ? "Sundry Creditors" : "Sundry Debtors";
        var parent = Mapping($"{kind}Group", "")?.ParentGroup ?? group;
        AddMaster(new TallyLedgerMaster(ledgerName, parent, Gstin: gstin, StateCode: stateCode, Registration: registration,
            PartyKind: kind, DefaultGroup: group), PartyIdentity(kind, id));
        return ledgerName;
    }

    private string AssignPartyName(string kind, Guid id, string name)
    {
        if (_partyNames.TryGetValue((kind, id), out var ledgerName))
        {
            return ledgerName;
        }

        var identity = PartyIdentity(kind, id);
        ledgerName = ChoosePartyName(identity, id, CleanDefaultName(name, kind));
        _claimedNames.TryAdd(ledgerName, identity);
        _partyNames.Add((kind, id), ledgerName);
        return ledgerName;
    }

    public string Sales(decimal rate, string? supplyClass)
    {
        if (!UsesSalesByRate)
        {
            return Ledger("Sales", "", "Sales", "Sales Accounts");
        }

        if (supplyClass is "NilRated" or "Exempt" or "NonGst")
        {
            var name = supplyClass switch
            {
                "NilRated" => "Sales Nil-rated",
                "Exempt" => "Sales Exempt",
                _ => "Sales Non-GST",
            };
            return Ledger("SalesExempt", supplyClass, name, "Sales Accounts");
        }

        var rateText = TallyProfileRules.Rate(rate);
        return Ledger("Sales", rateText, $"Sales @{rateText}%", "Sales Accounts");
    }

#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    public string Purchase(decimal rate, string? supplyClass)
#pragma warning restore IDE0060
    {
        var rateText = TallyProfileRules.Rate(rate);
        return Ledger("Purchase", rateText, $"Purchase @{rateText}%", "Purchase Accounts");
    }

#pragma warning disable CA1062 // An explicit null guard on builtIn would change exception behavior.
    public string VoucherType(string builtIn) =>
        _profile.VoucherTypeNames.GetValueOrDefault(builtIn.Replace(" ", "", StringComparison.Ordinal), builtIn);
#pragma warning restore CA1062

    private string ChoosePartyName(string identity, Guid id, string name)
    {
        var hex = id.ToString("N").ToUpperInvariant();
        foreach (var width in new[] { 4, 6, 8, 16, 32 })
        {
            var candidate = $"{Limit(name, 97 - width)} ({hex[..width]})";
            if (!_claimedNames.TryGetValue(candidate, out var owner) || owner == identity)
            {
                return candidate;
            }
        }

        return $"{Limit(name, 66)} ({hex})";
    }

    private void AddMaster(TallyLedgerMaster master, string identity)
    {
        if (master.PartyKind is not null && _masters.TryGetValue(master.Name, out var party) && party.Identity == identity)
        {
            var enriched = party.Master with
            {
                Gstin = party.Master.Gstin ?? master.Gstin,
                StateCode = party.Master.StateCode ?? master.StateCode,
                Registration = party.Master.Registration ?? master.Registration,
            };
            _masters[master.Name] = (enriched, identity);
            return;
        }

        if ((_claimedNames.TryGetValue(master.Name, out var claim) && claim != identity)
            || (_masters.TryGetValue(master.Name, out var current) && current.Master with { DefaultGroup = master.DefaultGroup } != master))
        {
            if (_errors.Count < 20)
            {
                _errors.Add(global::Intelibill.Application.Common.Errors.Errors.TallyExport.LedgerNameDuplicate(master.Name));
            }
            return;
        }

        _claimedNames.TryAdd(master.Name, identity);
        _masters.TryAdd(master.Name, (master, identity));
    }

    private static string PartyIdentity(string kind, Guid id) => $"{kind}:{id:D}";

    private static string LedgerIdentity(string role, string qualifier)
    {
        var canonical = role == "ExpenseUnpaidSource" ? "Cash" : role;
        return $"{canonical}:{qualifier}";
    }

    private static string CleanDefaultName(string value, string fallback)
    {
        var trimmed = string.Concat(value.Where(character => !char.IsControl(character) && !char.IsSurrogate(character))).Trim();
        return trimmed.Length == 0 || !TallyProfileRules.IsXmlText(trimmed) ? fallback : Limit(trimmed, 100);
    }

    private static string Limit(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength].TrimEnd();
}
