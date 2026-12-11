using System.Linq.Expressions;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Exports.Accounting;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Enums;
using BaseEntity = Intelibill.Domain.Common.BaseEntity;
using BusinessTimeZones = Intelibill.Domain.Common.BusinessTimeZones;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

#pragma warning disable CA1506 // Preserve query order and the shared export snapshot.
/// <summary>Reads non-sales voucher sources inside the caller's tenant-scoped export snapshot.</summary>
public sealed partial class TallySupplementalVouchers(ApplicationDbContext db, IBusinessClock clock) : ITallySupplementalVouchers
#pragma warning restore CA1506
{
#pragma warning disable CA1062 // An explicit null guard on ledgers would change exception behavior.
#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<ErrorOr<TallySupplementalResult>> ReadAsync(
        Guid shopId,
        DateOnly from,
        DateOnly toInclusive,
        DateTimeOffset requestedAt,
        TallyLedgerResolver ledgers,
        int remainingSourceRows,
        CancellationToken ct)
    {
        var budget = new ReadBudget(remainingSourceRows, ct);
        var shops = await budget.LoadAsync(db.Shops.Where(shop => shop.Id == shopId)
            .Select(shop => new { shop.Id, shop.BusinessTimeZoneId }), shop => shop.Id);
        if (budget.Exceeded)
        {
            return budget.LimitError;
        }

        if (shops.Count == 0)
        {
            return Errors.Shop.ShopNotFound;
        }

        var timeZoneId = shops[0].BusinessTimeZoneId;
        var zone = BusinessTimeZones.Resolve(timeZoneId);
        var window = new SourceWindow(shopId, from, toInclusive, timeZoneId, requestedAt,
            TallyBusinessDates.StartUtc(from, zone), TallyBusinessDates.EndUtc(toInclusive, zone));
        var vouchers = new VoucherCollector(ledgers);
        var payments = await ReadPaymentsAsync(window, budget, vouchers);
        if (RefuseProjection(payments, budget, ledgers))
        {
            return payments.Errors;
        }

        var purchases = await ReadPurchasesAsync(window, budget, vouchers);
        if (RefuseProjection(purchases, budget, ledgers))
        {
            return purchases.Errors;
        }

        var expenses = await ReadExpensesAsync(window, budget, vouchers);
        if (RefuseProjection(expenses, budget, ledgers))
        {
            return expenses.Errors;
        }

        var till = await ReadTillAsync(window, budget, vouchers);
        if (RefuseProjection(till, budget, ledgers))
        {
            return till.Errors;
        }

        var credit = await ReadStoreCreditAsync(window, budget, vouchers);
        if (RefuseProjection(credit, budget, ledgers))
        {
            return credit.Errors;
        }

        return new TallySupplementalResult(vouchers.Rows, vouchers.Voided, budget.Consumed);
    }
#pragma warning restore IB1004
#pragma warning restore CA1062

    private static bool RefuseProjection(
        ErrorOr<Success> result,
        ReadBudget budget,
        TallyLedgerResolver ledgers) =>
        result.IsError && (budget.Exceeded || !ledgers.IsDiscoveringMasters);

    private static AccountingVoucher Voucher(
        (string Id, string Number, string Type, DateOnly Date) header,
        IReadOnlyList<AccountingVoucherLine> lines,
        string? narration = null,
        string? reference = null,
        DateOnly? referenceDate = null,
        string? party = null) =>
        new(
            header.Id,
            header.Number,
            header.Type,
            header.Date,
            reference ?? header.Number,
            referenceDate ?? header.Date,
            narration,
            lines)
        { PartyLedger = party };

    private static string Cash(TallyLedgerResolver ledgers) => ledgers.Ledger("Cash", "", "Cash", "Cash-in-Hand");

    private static string RefundClearing(TallyLedgerResolver ledgers) =>
        ledgers.Ledger("RefundClearing", "", "Customer Refunds Clearing", "Current Liabilities");

    private static string Number(string prefix, Guid id) => $"{prefix}-{id:N}";

    private static ErrorOr<string> TenderLedger(
        TallyLedgerResolver ledgers,
        ReceiptTenderMethod method,
        Guid? bankId,
        IReadOnlyDictionary<Guid, BankLedgerSource> banks,
        string source,
        string number)
    {
        if (method == ReceiptTenderMethod.Cash)
        {
            return Cash(ledgers);
        }

        if (method == ReceiptTenderMethod.UnknownRecordedMethod)
        {
            var mapping = ledgers.Mapping("UnknownTender", "");
            return mapping is null
                ? ledgers.UnresolvedTender(source, number)
                : ledgers.Ledger("UnknownTender", "", mapping.LedgerName, mapping.ParentGroup);
        }

        if (bankId is { } id)
        {
            return SelectedBankLedger(ledgers, banks, id, source, number);
        }

        return method switch
        {
            ReceiptTenderMethod.Upi => ledgers.Ledger("UpiClearing", "", "UPI", "Bank Accounts"),
            ReceiptTenderMethod.Card => ledgers.Ledger("CardClearing", "", "Card", "Bank Accounts"),
            ReceiptTenderMethod.Cheque => ledgers.Ledger("ChequeClearing", "", "Cheque Clearing", "Bank Accounts"),
            ReceiptTenderMethod.BankTransfer => ledgers.Ledger("BankTransferClearing", "", "Bank Transfer Clearing", "Bank Accounts"),
            _ => ledgers.UnresolvedTender(source, number),
        };
    }

    private static ErrorOr<string> SelectedBankLedger(
        TallyLedgerResolver ledgers,
        IReadOnlyDictionary<Guid, BankLedgerSource> banks,
        Guid id,
        string source,
        string number)
    {
        var qualifier = id.ToString("D");
        if (banks.TryGetValue(id, out var bank))
        {
            return ledgers.Ledger("Bank", qualifier, TallyExportCatalog.BankName(bank.Name, bank.LastFour), "Bank Accounts");
        }

        var mapping = ledgers.Mapping("Bank", qualifier);
        return mapping is null
            ? ledgers.UnresolvedTender(source, number)
            : ledgers.Ledger("Bank", qualifier, mapping.LedgerName, mapping.ParentGroup);
    }

    private async Task<Dictionary<Guid, BankLedgerSource>> ReadBanksAsync(
        Guid shopId,
        IEnumerable<Guid?> bankIds,
        ReadBudget budget)
    {
        var ids = bankIds.OfType<Guid>().Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var rows = await budget.LoadAsync(db.BankAccounts.Where(bank => bank.ShopId == shopId && ids.Contains(bank.Id))
            .Select(bank => new
            {
                bank.Id,
                bank.BankName,
                LastFour = bank.AccountNumber.Substring(Math.Max(0, bank.AccountNumber.Length - 4)),
            }), row => row.Id);
        return rows.ToDictionary(bank => bank.Id, bank => new BankLedgerSource(bank.BankName, bank.LastFour));
    }

    private sealed record BankLedgerSource(string Name, string LastFour);

    private sealed record SourceWindow(
        Guid ShopId,
        DateOnly From,
        DateOnly To,
        string TimeZoneId,
        DateTimeOffset Now,
        DateTimeOffset StartUtc,
        DateTimeOffset EndUtc)
    {
        public bool Contains(DateOnly date) => date >= From && date <= To;
    }

    private sealed class VoucherCollector(TallyLedgerResolver ledgers)
    {
        public TallyLedgerResolver Ledgers { get; } = ledgers;
        public List<AccountingVoucher> Rows { get; } = [];
        public HashSet<string> Voided { get; } = [with(StringComparer.Ordinal)];
    }

    private sealed class ReadBudget(int limit, CancellationToken ct)
    {
        private readonly TallySourceBudget _sourceRows = new(limit);
        private Error? _limitError;

        public int Consumed => _sourceRows.Used;
        public bool Exceeded => _limitError.HasValue;
        public Error LimitError => _limitError!.Value;

        public Task<IReadOnlyList<T>> LoadAsync<T>(IQueryable<T> query) where T : BaseEntity =>
            LoadAsync(query, row => row.Id);

        public async Task<IReadOnlyList<T>> LoadAsync<T>(IQueryable<T> query, Expression<Func<T, Guid>> byId) where T : class
        {
            if (Exceeded)
            {
                return [];
            }

            var rows = new List<T>();
            Func<T, Guid>? rowId = null;
            Guid? cursor = null;
            while (true)
            {
                var next = cursor is { } last ? After(query, byId, last) : query;
                var page = await _sourceRows.ReadAsync(next.AsNoTracking().OrderBy(byId).Take(ExportReadLimits.PageSize), ct);
                if (page.IsError)
                {
                    _limitError = page.FirstError;
                    return [];
                }

                rows.AddRange(page.Value);
                if (page.Value.Count < ExportReadLimits.PageSize)
                {
                    return rows;
                }

                rowId ??= byId.Compile();
                cursor = rowId(page.Value[^1]);
            }
        }

        private static IQueryable<T> After<T>(IQueryable<T> query, Expression<Func<T, Guid>> byId, Guid cursor)
        {
            Expression<Func<Guid>> last = () => cursor;
            var compare = Expression.Call(byId.Body, nameof(Guid.CompareTo), Type.EmptyTypes, last.Body);
            var predicate = Expression.GreaterThan(compare, Expression.Constant(0));
            return query.Where(Expression.Lambda<Func<T, bool>>(predicate, byId.Parameters));
        }
    }
}
