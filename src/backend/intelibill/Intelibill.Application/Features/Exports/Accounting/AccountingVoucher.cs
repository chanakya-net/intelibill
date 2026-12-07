namespace Intelibill.Application.Features.Exports.Accounting;

/// <summary>
/// A double-entry voucher, format-neutral, as it must balance before any renderer writes it.
/// <see cref="Reference"/> names the document it adjusts or reverses, dated <see cref="ReferenceDate"/>.
/// </summary>
public sealed record AccountingVoucher(
    string RemoteId,
    string Number,
    string Type,
    DateOnly Date,
    string Reference,
    DateOnly ReferenceDate,
    string? Narration,
    IReadOnlyList<AccountingVoucherLine> Lines)
{
    public string? PartyLedger { get; init; }
    public AccountingVoucherGst? Gst { get; init; }
    public IReadOnlyList<AccountingInventoryLine> Inventory { get; init; } = [];

    public decimal Debits => Lines.Where(l => l.IsDebit).Sum(l => l.Amount);
    public decimal Credits => Lines.Where(l => !l.IsDebit).Sum(l => l.Amount);
}

public sealed record AccountingVoucherLine(string Ledger, decimal Amount, bool IsDebit)
{
    public AccountingBillAllocation? Bill { get; init; }
    public IReadOnlyList<AccountingBillAllocation> Bills { get; init; } = [];
}

public sealed record AccountingVoucherGst(
    string? CompanyGstin,
    string? CompanyState,
    string? PartyName,
    string? PartyGstin,
    string? PartyState,
    string? PlaceOfSupply)
{
    public string? PartyRegistrationType { get; init; }
}
