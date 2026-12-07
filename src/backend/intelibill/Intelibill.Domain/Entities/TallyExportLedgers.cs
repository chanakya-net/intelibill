namespace Intelibill.Domain.Entities;

public sealed class TallyLedgerMapping
{
    public Guid ShopId { get; init; }
    public string Role { get; init; } = "";
    public string Qualifier { get; init; } = "";
    public string LedgerName { get; private set; } = "";
    public string ParentGroup { get; private set; } = "";

    public void SetNames(string ledgerName, string parentGroup)
    {
        LedgerName = ledgerName;
        ParentGroup = parentGroup;
    }
}

public sealed class TallyPartyLedger
{
    public Guid ShopId { get; init; }
    public string PartyKind { get; init; } = "";
    public Guid PartyId { get; init; }
    public string LedgerName { get; init; } = "";
    public string LedgerNameKey { get; init; } = "";
    public Guid FirstExportedBatchId { get; init; }
}
