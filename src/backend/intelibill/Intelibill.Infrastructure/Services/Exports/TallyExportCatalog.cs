using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Sales.Services;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

public sealed class TallyExportCatalog(ApplicationDbContext db)
{
    internal async Task<ErrorOr<TallyCatalogData>> ReadBankNamesAsync(Guid shopId, int remainingRows, CancellationToken ct)
    {
        var accounts = db.BankAccounts.AsNoTracking().Where(bank => bank.ShopId == shopId);
        var count = await accounts.CountAsync(ct);
        if (count > remainingRows)
        {
            return Limit(count);
        }

        var rows = await accounts.OrderBy(bank => bank.Id)
            .Select(bank => new { bank.Id, bank.BankName, bank.AccountNumber })
            .ToListAsync(ct);
        var names = rows.ToDictionary(row => row.Id, row => BankName(row.BankName, row.AccountNumber));
        return new TallyCatalogData(names, count);
    }

    internal async Task<ErrorOr<int>> SeedPartiesAsync(
        Guid shopId,
        TallyLedgerResolver resolver,
        int remainingRows,
        CancellationToken ct)
    {
        var customers = db.Customers.AsNoTracking().Where(row => row.ShopId == shopId);
        var suppliers = db.Suppliers.AsNoTracking().Where(row => row.ShopId == shopId);
        var count = await customers.CountAsync(ct) + await suppliers.CountAsync(ct);
        if (count > remainingRows)
        {
            return Limit(count);
        }

        var customerRows = await customers.OrderBy(row => row.Id).ToListAsync(ct);
        var supplierRows = await suppliers.OrderBy(row => row.Id).ToListAsync(ct);
        var parties = customerRows.Select(row =>
            new TallyPartyDirectoryEntry("Customer", row.Id, row.Name, row.Gstin, row.StateCode, row.EffectiveRegistrationType.ToString()))
            .Concat(supplierRows.Select(row =>
                new TallyPartyDirectoryEntry("Supplier", row.Id, row.Name, row.Gstin, row.StateCode, row.RegistrationType.ToString())))
            .ToList();
        resolver.SeedPartyDirectory(parties);
        return count;
    }

    internal async Task<ErrorOr<TallyMasterCatalogData>> PopulateMastersAsync(
        Guid shopId,
        TallyLedgerResolver resolver,
        TallyCatalogData banks,
        TallyProfileDto profile,
        int remainingRows,
        CancellationToken ct)
    {
        var categories = db.ExpenseCategories.AsNoTracking().Where(row => row.ShopId == shopId);
        var stock = db.Items.AsNoTracking().Where(row => row.ShopId == shopId);

        var count = await categories.CountAsync(ct);
        if (profile.InvoiceMode == TallyProfileRules.ItemInvoice)
        {
            count += await stock.CountAsync(ct);
        }

        if (count > remainingRows)
        {
            return Limit(count);
        }

        resolver.AddPartyMasters();
        foreach (var row in await categories.OrderBy(row => row.Id).ToListAsync(ct))
        {
            resolver.Ledger("ExpenseCategory", row.Id.ToString("D"), row.Name, "Indirect Expenses");
        }

        foreach (var (id, name) in banks.BankNames)
        {
            resolver.Ledger("Bank", id.ToString("D"), name, "Bank Accounts");
        }

        AddDefaultMasters(resolver, profile.Mappings);
        var items = profile.InvoiceMode == TallyProfileRules.ItemInvoice
            ? await stock.OrderBy(row => row.Id)
                .Select(row => new TallyStockMaster(row.Id, row.Name, row.UnitCode, row.QuantityScale,
                    row.HsnCode, row.DefaultTaxRatePercent, row.SupplyClass)).ToListAsync(ct)
            : [];
        return new TallyMasterCatalogData(items, count);
    }

    internal static string BankName(string name, string accountNumber) =>
        $"{name} {accountNumber[Math.Max(0, accountNumber.Length - 4)..]}".Trim();

    private static Error Limit(int count) =>
        Errors.Export.ReadLimitExceeded(ExportReadLimits.SourceRows, count, "tally", "xml");

    private static void AddDefaultMasters(TallyLedgerResolver resolver, IReadOnlyList<TallyLedgerMappingDto> mappings)
    {
        TallySalesVoucherBuilder.Cash(resolver);
        resolver.Ledger("Sales", "", "Sales", "Sales Accounts");
        resolver.Ledger("UpiClearing", "", "UPI", "Bank Accounts");
        resolver.Ledger("CardClearing", "", "Card", "Bank Accounts");
        resolver.Ledger("StoreCreditLiability", "", "Credit Note Liability", "Current Liabilities");
        foreach (var mapping in mappings.Where(mapping => !TallyProfileRules.IsGroupRole(mapping.Role)))
        {
            if (!resolver.HasMaster(mapping.LedgerName))
            {
                AddMappedMaster(resolver, mapping);
            }
        }
    }

    private static void AddMappedMaster(TallyLedgerResolver resolver, TallyLedgerMappingDto mapping)
    {
        var head = mapping.Qualifier.Split(':')[0] switch
        {
            "Cgst" => "Central Tax",
            "Sgst" or "Utgst" => "State Tax",
            "Igst" => "Integrated Tax",
            "Cess" => "Cess",
            _ => null,
        };
        resolver.Ledger(mapping.Role, mapping.Qualifier, mapping.LedgerName, DefaultParent(mapping.Role), head);
    }

    private static string DefaultParent(string role) => role switch
    {
        "Sales" or "SalesExempt" => "Sales Accounts",
        "Purchase" => "Purchase Accounts",
        "OutputTax" or "InputTax" or "RcmInputTax" or "RcmOutputLiability" => "Duties & Taxes",
        "Cash" or "ExpenseUnpaidSource" => "Cash-in-Hand",
        "Bank" or "UpiClearing" or "CardClearing" or "ChequeClearing" or "BankTransferClearing" => "Bank Accounts",
        "StoreCreditLiability" or "StoreCreditVoidClearing" or "RefundClearing" => "Current Liabilities",
        "StoreCreditForfeited" => "Indirect Incomes",
        "ExpenseCategory" or "RoundOff" or "CashShortExcess" or "SalesReturnAdjustments" => "Indirect Expenses",
        "WalkInDebtor" => "Sundry Debtors",
        _ => "Suspense A/c",
    };

}

internal sealed record TallyCatalogData(IReadOnlyDictionary<Guid, string> BankNames, int SourceRows);

internal sealed record TallyMasterCatalogData(IReadOnlyList<TallyStockMaster> Stock, int SourceRows);
