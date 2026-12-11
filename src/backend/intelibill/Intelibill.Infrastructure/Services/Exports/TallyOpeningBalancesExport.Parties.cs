using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Features.Exports.Tally;
using Intelibill.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Infrastructure.Services.Exports;

internal sealed partial class TallyOpeningBalancesExport
{
    private async Task<ErrorOr<List<TallyOpeningParty>>> ReadCustomersAsync(
        OpeningRead scope, List<OpeningAllocation> allocations, CancellationToken ct)
    {
        var ledger = await scope.Budget.ReadAsync(db.CustomerLedgerEntries.AsNoTracking()
            .Where(row => row.ShopId == scope.ShopId && row.EntryDate <= scope.AsOf)
            .OrderBy(row => row.Id)
            .Select(row => new { row.CustomerId, row.SaleId, row.EntryType, row.Amount }), ct);
        if (ledger.IsError)
        {
            return ledger.Errors;
        }

        var partyIds = ledger.Value.Select(row => row.CustomerId).Distinct().ToArray();
        var customers = await scope.Budget.ReadAsync(db.Customers.AsNoTracking()
            .Where(row => row.ShopId == scope.ShopId && partyIds.Contains(row.Id))
            .OrderBy(row => row.Id)
            .Select(row => new { row.Id, row.Name, row.Gstin, row.StateCode, row.RegistrationType }), ct);
        if (customers.IsError)
        {
            return customers.Errors;
        }

        if (customers.Value.Count != partyIds.Length)
        {
            return MissingParty();
        }

        var saleIds = ledger.Value.Where(row => row.SaleId.HasValue).Select(row => row.SaleId!.Value).Distinct().ToArray();
        var sales = await scope.Budget.ReadAsync(db.Sales.AsNoTracking()
            .Where(row => row.ShopId == scope.ShopId && saleIds.Contains(row.Id))
            .OrderBy(row => row.Id)
            .Select(row => new OpeningDocument(row.Id, row.InvoiceNumber, row.BusinessDate)), ct);
        if (sales.IsError)
        {
            return sales.Errors;
        }

        var partyMap = customers.Value.ToDictionary(row => row.Id, row =>
            new OpeningParty(row.Name, row.Gstin, row.StateCode, row.RegistrationType?.ToString()));
        var movements = ledger.Value.Select(row => new OpeningMovement(
            row.CustomerId, row.SaleId, row.EntryType.ToBalanceDelta(row.Amount)));
        return Parties("Customer", partyMap, sales.Value, movements, allocations, (PaymentAllocationTargetType.CustomerInvoice, 1m));
    }

    private async Task<ErrorOr<List<TallyOpeningParty>>> ReadSuppliersAsync(
        OpeningRead scope, List<OpeningAllocation> allocations, CancellationToken ct)
    {
        var ledger = await scope.Budget.ReadAsync(db.SupplierLedgerEntries.AsNoTracking()
            .Where(row => row.ShopId == scope.ShopId && row.EntryDate <= scope.AsOf)
            .OrderBy(row => row.Id)
            .Select(row => new { row.SupplierId, row.SupplierBillId, row.EntryType, row.Amount, row.UpdatedAt }), ct);
        if (ledger.IsError)
        {
            return ledger.Errors;
        }

        if (ledger.Value.Any(row => row.UpdatedAt >= scope.Cutoff))
        {
            return Errors.Export.VoucherInvalid("Opening balances", "a supplier ledger entry was reassigned after the selected date");
        }

        var partyIds = ledger.Value.Select(row => row.SupplierId).Distinct().ToArray();
        var suppliers = await scope.Budget.ReadAsync(db.Suppliers.AsNoTracking()
            .Where(row => row.ShopId == scope.ShopId && partyIds.Contains(row.Id))
            .OrderBy(row => row.Id)
            .Select(row => new { row.Id, row.Name, row.Gstin, row.StateCode, row.RegistrationType }), ct);
        if (suppliers.IsError)
        {
            return suppliers.Errors;
        }

        if (suppliers.Value.Count != partyIds.Length)
        {
            return MissingParty();
        }

        var billIds = ledger.Value.Where(row => row.SupplierBillId.HasValue).Select(row => row.SupplierBillId!.Value).Distinct().ToArray();
        var documents = await ReadSupplierReferencesAsync(scope, billIds, ct);
        if (documents.IsError)
        {
            return documents.Errors;
        }

        var partyMap = suppliers.Value.ToDictionary(row => row.Id, row =>
            new OpeningParty(row.Name, row.Gstin, row.StateCode, row.RegistrationType.ToString()));
        var journal = ledger.Value.Select(row => new OpeningMovement(
            row.SupplierId,
            row.SupplierBillId.HasValue ? documents.Value.References.GetValueOrDefault(row.SupplierBillId.Value) : null,
            row.EntryType == SupplierLedgerEntryType.PaymentMade ? -row.Amount : row.Amount));
        var vendorAllocations = allocations.Select(row => row with
        {
            DocumentId = documents.Value.References.GetValueOrDefault(row.DocumentId, row.DocumentId)
        }).ToList();
        return Parties("Supplier", partyMap, documents.Value.Documents, journal,
            vendorAllocations, (PaymentAllocationTargetType.SupplierBill, -1m));
    }

    private async Task<ErrorOr<SupplierDocuments>> ReadSupplierReferencesAsync(
        OpeningRead scope, Guid[] billIds, CancellationToken ct)
    {
        var bills = await scope.Budget.ReadAsync(db.SupplierBills.AsNoTracking()
            .Where(row => row.ShopId == scope.ShopId && billIds.Contains(row.Id))
            .OrderBy(row => row.Id)
            .Select(row => new { row.Id, row.OriginalBillId, row.SupplierDocumentNumber, row.SupplierDocumentDate, row.DocumentType }), ct);
        if (bills.IsError)
        {
            return bills.Errors;
        }

        if (bills.Value.Count != billIds.Length)
        {
            return MissingDocument();
        }

        var originals = bills.Value.Where(row => row.DocumentType != SupplierBillDocumentType.Invoice && row.OriginalBillId.HasValue)
            .Select(row => row.OriginalBillId!.Value).Except(billIds).Distinct().ToArray();
        var originalDocs = await scope.Budget.ReadAsync(db.SupplierBills.AsNoTracking()
            .Where(row => row.ShopId == scope.ShopId && originals.Contains(row.Id))
            .OrderBy(row => row.Id)
            .Select(row => new OpeningDocument(row.Id, row.SupplierDocumentNumber, row.SupplierDocumentDate)), ct);
        if (originalDocs.IsError)
        {
            return originalDocs.Errors;
        }

        var references = bills.Value.ToDictionary(
            row => row.Id, row => row.DocumentType != SupplierBillDocumentType.Invoice ? row.OriginalBillId ?? row.Id : row.Id);
        var documents = bills.Value.Select(row => new OpeningDocument(row.Id, row.SupplierDocumentNumber, row.SupplierDocumentDate))
            .Concat(originalDocs.Value).ToList();
        return new SupplierDocuments(documents, references);
    }

    private static ErrorOr<List<TallyOpeningParty>> Parties(
        string kind,
        Dictionary<Guid, OpeningParty> parties,
        List<OpeningDocument> documents,
        IEnumerable<OpeningMovement> ledger,
        List<OpeningAllocation> allocations,
        (PaymentAllocationTargetType Type, decimal Sign) side)
    {
        var (type, sign) = side;
        var byParty = ledger.ToLookup(row => row.PartyId);
        var byDocument = documents.ToDictionary(row => row.Id);
        var byAllocation = allocations.Where(row => row.Type == type).ToLookup(row => row.PartyId);
        var result = new List<TallyOpeningParty>();
        foreach (var (id, party) in parties.OrderBy(row => row.Key))
        {
            var movements = byParty[id];
            var net = movements.Sum(row => row.Amount) * sign;
            var bills = OpeningBills(movements, byAllocation[id], byDocument, sign);
            if (bills.IsError)
            {
                return bills.Errors;
            }

            if (net == 0m && bills.Value.Count == 0)
            {
                continue;
            }

            result.Add(new TallyOpeningParty(kind, id, party.Name, party.Gstin, party.StateCode, party.Registration, net, bills.Value));
        }

        return result;
    }

    private static ErrorOr<List<TallyOpeningBill>> OpeningBills(
        IEnumerable<OpeningMovement> movements,
        IEnumerable<OpeningAllocation> allocations,
        Dictionary<Guid, OpeningDocument> documents,
        decimal sign)
    {
        var byDocument = movements.Where(row => row.DocumentId.HasValue)
            .Select(row => (Id: row.DocumentId!.Value, row.Amount))
            .Concat(allocations.Select(row => (Id: row.DocumentId, Amount: -row.Amount)))
            .GroupBy(row => row.Id);
        var bills = new List<TallyOpeningBill>();
        foreach (var group in byDocument)
        {
            var balance = group.Sum(row => row.Amount) * sign;
            if (balance == 0m)
            {
                continue;
            }

            if (!documents.TryGetValue(group.Key, out var document))
            {
                return MissingDocument();
            }

            if (!TallyProfileRules.IsXmlText(document.Number))
            {
                return Errors.Export.VoucherInvalid("Opening balances", "a bill reference contains unsupported XML characters");
            }

            bills.Add(new TallyOpeningBill(document.Number, document.Date, balance));
        }

        var duplicate = bills.GroupBy(row => row.Number, StringComparer.OrdinalIgnoreCase).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            return DuplicateReference(duplicate.Key);
        }

        return bills.OrderBy(row => row.Date).ThenBy(row => row.Number, StringComparer.Ordinal).ToList();
    }

    private static Error MissingParty() =>
        Errors.Export.VoucherInvalid("Opening balances", "a party referenced by the ledger is unavailable");

    private static Error MissingDocument() =>
        Errors.Export.VoucherInvalid("Opening balances", "a bill referenced by the ledger is unavailable");

    private sealed record OpeningParty(string Name, string? Gstin, string? StateCode, string? Registration);
    private sealed record OpeningDocument(Guid Id, string Number, DateOnly Date);
    private sealed record OpeningMovement(Guid PartyId, Guid? DocumentId, decimal Amount);
    private sealed record OpeningAllocation(Guid PartyId, PaymentAllocationTargetType Type, Guid DocumentId, decimal Amount);
    private sealed record SupplierDocuments(List<OpeningDocument> Documents, Dictionary<Guid, Guid> References);
}
