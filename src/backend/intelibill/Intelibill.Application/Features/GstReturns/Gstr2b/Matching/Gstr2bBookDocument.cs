using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Matching;

public sealed record Gstr2bBookDocument(
    Guid SupplierBillId,
    string SupplierGstin,
    Gstr2bDocumentKind DocumentKind,
    string DocumentNumber,
    DateOnly DocumentDate,
    decimal DocumentValue,
    string? PlaceOfSupplyStateCode,
    bool ReverseCharge,
    Gstr2bAmounts Amounts,
    string? SupplierName = null,
    DateTimeOffset? RecordedAt = null)
{
    public Gstr2bDocumentKey Key => Gstr2bDocumentKey.Create(SupplierGstin, DocumentKind, DocumentNumber, DocumentDate);
}
