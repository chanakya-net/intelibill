using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed partial class TallyOpeningBalancesExport(ApplicationDbContext db) : ITallyOpeningBalancesExport
{
    public async Task<ErrorOr<TallyOpeningBalances>> LoadAsync(
        Guid shopId, DateOnly asOf, TimeZoneInfo shopTimeZone, bool includeStock, int remainingSourceRows, CancellationToken ct)
    {
        var cutoff = TallyBusinessDates.EndUtc(asOf, shopTimeZone);
        var scope = new OpeningRead(shopId, asOf, cutoff, new TallySourceBudget(remainingSourceRows));
        var netAllocations = await ReadActiveAllocationsAsync(scope, ct);
        if (netAllocations.IsError)
        {
            return netAllocations.Errors;
        }

        var customers = await ReadCustomersAsync(scope, netAllocations.Value, ct);
        if (customers.IsError)
        {
            return customers.Errors;
        }

        var suppliers = await ReadSuppliersAsync(scope, netAllocations.Value, ct);
        if (suppliers.IsError)
        {
            return suppliers.Errors;
        }

        var cash = await ReadCashAsync(scope, cutoff, ct);
        if (cash.IsError)
        {
            return cash.Errors;
        }

        var banks = await scope.Budget.ReadAsync(db.BankAccounts.AsNoTracking()
            .Where(bank => bank.ShopId == shopId && bank.CreatedAt < cutoff)
            .OrderBy(bank => bank.Id)
            .Select(bank => new { bank.Id, bank.BankName, bank.AccountNumber }), ct);
        if (banks.IsError)
        {
            return banks.Errors;
        }

        var stock = includeStock
            ? await TallyOpeningStock.ReadAsync(db, shopId, cutoff, scope.Budget, ct)
            : new List<TallyOpeningStockBatch>();
        if (stock.IsError)
        {
            return stock.Errors;
        }

        var parties = customers.Value.Concat(suppliers.Value).ToArray();
        var bankMasters = banks.Value.Select(bank => new TallyOpeningBank(
            bank.Id, TallyExportCatalog.BankName(bank.BankName, bank.AccountNumber))).ToArray();
        return new TallyOpeningBalances(asOf, parties, cash.Value, bankMasters, stock.Value);
    }

    private async Task<ErrorOr<decimal>> ReadCashAsync(OpeningRead scope, DateTimeOffset cutoff, CancellationToken ct)
    {
        var closes = await scope.Budget.ReadAsync(
            from close in db.TillCloses.AsNoTracking()
            join session in db.TillSessions.AsNoTracking() on close.SessionId equals session.Id
            where close.ShopId == scope.ShopId && session.ShopId == scope.ShopId
                && close.BusinessDate <= scope.AsOf && close.ClosedAt < cutoff
            orderby close.ClosedAt descending, close.Id
            select new { session.TillId, close.CountedCash }, ct);
        return closes.IsError
            ? closes.Errors
            : closes.Value.DistinctBy(row => row.TillId).Sum(row => row.CountedCash);
    }

    private async Task<ErrorOr<List<OpeningAllocation>>> ReadActiveAllocationsAsync(OpeningRead scope, CancellationToken ct)
    {
        return await scope.Budget.ReadAsync(
            from allocation in db.PaymentAllocations.AsNoTracking()
            join receipt in db.PaymentReceipts.AsNoTracking() on allocation.ReceiptId equals receipt.Id
            where allocation.ShopId == scope.ShopId && allocation.CreatedAt < scope.Cutoff
                && receipt.ShopId == scope.ShopId && receipt.BusinessDate <= scope.AsOf
                && !db.PaymentReversals.Any(reversal => reversal.ShopId == scope.ShopId && reversal.ReceiptId == receipt.Id
                    && reversal.BusinessDate <= scope.AsOf)
            orderby allocation.Id
            select new OpeningAllocation(receipt.PartyId, allocation.TargetType, allocation.TargetId, allocation.Amount), ct);
    }

    private static Error DuplicateReference(string number) =>
        Errors.Export.VoucherInvalid("Opening balances", $"more than one outstanding bill uses reference {number} for the same party");

    private sealed record OpeningRead(Guid ShopId, DateOnly AsOf, DateTimeOffset Cutoff, TallySourceBudget Budget);
}
