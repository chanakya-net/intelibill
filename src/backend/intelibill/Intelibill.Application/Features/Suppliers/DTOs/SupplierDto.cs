
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Suppliers.DTOs;

public sealed record SupplierDto(
    Guid SupplierId,
    string Name,
    string? ContactPersonName,
    string? ContactPersonPhone,
    string? Address,
    string? City,
    string? StateCode,
    string? Pin,
    bool IsSystem,
    bool IsActive,
    bool IsPreferred,
    decimal BalanceDue)
{
    public string? StateName { get; init; }
    public SupplierRegistrationType RegistrationType { get; init; }
    public string? Gstin { get; init; }
    public string? Pan { get; init; }
    public string? LegalName { get; init; }
}
