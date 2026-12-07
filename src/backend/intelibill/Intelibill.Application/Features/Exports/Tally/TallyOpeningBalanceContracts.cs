using ErrorOr;

namespace Intelibill.Application.Features.Exports.Tally;

public interface ITallyOpeningBalancesExport
{
    Task<ErrorOr<TallyOpeningBalances>> LoadAsync(
        Guid shopId, DateOnly asOf, TimeZoneInfo shopTimeZone, bool includeStock, int remainingSourceRows, CancellationToken ct);
}

/// <summary>Monetary opening amounts are positive for a debit and negative for a credit.</summary>
public sealed record TallyOpeningBalances(
    DateOnly AsOf,
    IReadOnlyList<TallyOpeningParty> Parties,
    decimal CountedCash,
    IReadOnlyList<TallyOpeningBank> Banks,
    IReadOnlyList<TallyOpeningStockBatch> Stock);

public sealed record TallyOpeningParty(
    string Kind,
    Guid Id,
    string Name,
    string? Gstin,
    string? StateCode,
    string? Registration,
    decimal Balance,
    IReadOnlyList<TallyOpeningBill> Bills);

public sealed record TallyOpeningBill(string Number, DateOnly Date, decimal Balance);
public sealed record TallyOpeningBank(Guid Id, string Name);
public sealed record TallyOpeningStockBatch(TallyStockMaster Item, Guid BatchId, decimal Quantity, decimal Rate, decimal Value);
