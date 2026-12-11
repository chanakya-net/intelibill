using ErrorOr;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Entities;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed partial class TallySupplementalVouchers
{
    private async Task<ErrorOr<Success>> ReadStoreCreditAsync(SourceWindow window, ReadBudget budget, VoucherCollector vouchers)
    {
        var notes = await budget.LoadAsync(db.CreditNotes.Where(note => note.ShopId == window.ShopId
            && note.AvailableBalance > 0m
            && ((note.ExpiresAt >= window.StartUtc && note.ExpiresAt < window.EndUtc && note.ExpiresAt <= window.Now)
                || (note.VoidedAt >= window.StartUtc && note.VoidedAt < window.EndUtc))));
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        if (notes.Count == 0)
        {
            return Result.Success;
        }

        var returnIds = notes.Where(note => note.VoidedAt.HasValue).Select(note => note.SaleReturnId).Distinct().ToArray();
        var returns = await budget.LoadAsync(db.SaleReturns.Where(source => source.ShopId == window.ShopId && returnIds.Contains(source.Id))
            .Select(source => new { source.Id, source.VoidedAt }), row => row.Id);
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        var returnVoids = returns.ToDictionary(source => source.Id, source => source.VoidedAt);
        foreach (var note in notes.OrderBy(note => note.Id))
        {
            AddStoreCreditPosting(note, returnVoids.GetValueOrDefault(note.SaleReturnId), window, vouchers);
        }

        return Result.Success;
    }

    private void AddStoreCreditPosting(CreditNote note, DateTimeOffset? returnVoidAt, SourceWindow window, VoucherCollector vouchers)
    {
        var posting = FindStoreCreditTerminalPosting(note.ExpiresAt, note.IsVoided, note.VoidedAt, returnVoidAt, window.Now);
        if (posting is null)
        {
            return;
        }

        var date = clock.GetBusinessDate(posting.Instant, window.TimeZoneId);
        if (!window.Contains(date))
        {
            return;
        }

        var ledgers = vouchers.Ledgers;
        var liability = StoreCreditLiability(ledgers);
        var counter = posting.IsExpiry ? StoreCreditForfeiture(ledgers) : StoreCreditVoidClearing(ledgers);
        var suffix = posting.IsExpiry ? "-expiry" : "-void";
        var numberSuffix = posting.IsExpiry ? "-EXPIRY" : "-VOID";
        vouchers.Rows.Add(Voucher(($"{note.Id:D}{suffix}", note.Code + numberSuffix, "Journal", date),
            [new(liability, note.AvailableBalance, true), new(counter, note.AvailableBalance, false)],
            posting.IsExpiry ? null : note.VoidReason, note.Code));
    }

#pragma warning disable CA1062 // An explicit null guard on ledgers would change exception behavior.
    public static string StoreCreditReturnReversalLedger(TallyLedgerResolver ledgers, CreditNote? note, DateTimeOffset returnVoidAt)
    {
        if (note is null)
        {
            return StoreCreditLiability(ledgers);
        }

        var posting = FindStoreCreditTerminalPosting(note.ExpiresAt, note.IsVoided, note.VoidedAt, returnVoidAt, returnVoidAt);
        if (posting is null || posting.Instant >= returnVoidAt)
        {
            return StoreCreditLiability(ledgers);
        }

        return posting.IsExpiry ? StoreCreditForfeiture(ledgers) : StoreCreditVoidClearing(ledgers);
    }
#pragma warning restore CA1062

    private static string StoreCreditLiability(TallyLedgerResolver ledgers) =>
        ledgers.Ledger("StoreCreditLiability", "", "Credit Note Liability", "Current Liabilities");

    private static string StoreCreditForfeiture(TallyLedgerResolver ledgers) =>
        ledgers.Ledger("StoreCreditForfeited", "", "Store Credit Forfeited", "Indirect Incomes");

    private static string StoreCreditVoidClearing(TallyLedgerResolver ledgers) =>
        ledgers.Ledger("StoreCreditVoidClearing", "", "Store Credit Void Clearing", "Current Liabilities");

    internal static StoreCreditPosting? FindStoreCreditTerminalPosting(
        DateTimeOffset? expiresAt,
        bool isVoided,
        DateTimeOffset? voidedAt,
        DateTimeOffset? returnVoidAt,
        DateTimeOffset now)
    {
        // Legacy undated voids do not establish whether the credit had already expired.
        if (isVoided && voidedAt is null)
        {
            return null;
        }

        if (expiresAt is { } expiry && expiry <= now && (voidedAt is null || expiry < voidedAt))
        {
            return new(expiry, IsExpiry: true);
        }

        if (voidedAt is { } standalone && standalone != returnVoidAt)
        {
            return new(standalone, IsExpiry: false);
        }

        return null;
    }

    internal sealed record StoreCreditPosting(DateTimeOffset Instant, bool IsExpiry);
}
