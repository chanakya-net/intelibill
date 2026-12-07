using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;

namespace Intelibill.Application.Features.Suppliers.DTOs;

internal static class SupplierReadMapping
{
    internal static async Task<IReadOnlyList<SupplierDto>> EnrichAsync(Guid shopId, IReadOnlyList<Supplier> suppliers,
        ISupplierLedgerEntryRepository ledger, CancellationToken ct)
    {
        var balances = await ledger.GetSupplierBalancesAsync(shopId, suppliers.Select(s => s.Id).ToArray(), ct);
        return suppliers.Select(s => ToDto(s, balances.GetValueOrDefault(s.Id))).ToList();
    }

    internal static SupplierDto ToDto(Supplier supplier, decimal balanceDue = 0m) =>
        new(
            supplier.Id,
            supplier.IsSystem ? "Unassigned" : supplier.Name,
            supplier.ContactPersonName,
            supplier.ContactPersonPhone,
            supplier.Address,
            supplier.City,
            supplier.State,
            supplier.Pin,
            supplier.IsSystem,
            supplier.IsActive,
            supplier.IsPreferred,
            balanceDue);
}
