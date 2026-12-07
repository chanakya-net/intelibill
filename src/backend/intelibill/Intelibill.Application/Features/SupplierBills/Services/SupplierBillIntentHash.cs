using Intelibill.Application.Common.Operations;
using static Intelibill.Application.Common.Operations.FinancialOperationHasher;

namespace Intelibill.Application.Features.SupplierBills.Services;

internal static class SupplierBillIntentHash
{
    internal static string ForRecord(SupplierBillRequest request) =>
        FinancialOperationHasher.Compute(request with
        {
            SupplierDocumentNumber = request.SupplierDocumentNumber.Trim(),
            PlaceOfSupplyStateCode = TrimOptional(request.PlaceOfSupplyStateCode),
            DocumentTotal = NormalizeAmount(request.DocumentTotal),
            RoundOff = NormalizeAmount(request.RoundOff),
            Notes = TrimOptional(request.Notes),
            ExternalSelfInvoiceNumber = TrimOptional(request.ExternalSelfInvoiceNumber),
            Lines = request.Lines.Select(NormalizeLine).ToArray(),
            OperationKey = null,
        });

    private static SupplierBillLineRequest NormalizeLine(SupplierBillLineRequest line) => line with
    {
        Description = line.Description?.Trim()!,
        HsnSac = line.HsnSac?.Trim()!,
        Uqc = line.Uqc?.Trim().ToUpperInvariant()!,
        Quantity = NormalizeAmount(line.Quantity),
        TaxableValue = NormalizeAmount(line.TaxableValue),
        RatePercent = NormalizeAmount(line.RatePercent),
        CessRatePercent = NormalizeAmount(line.CessRatePercent),
        TaxOverride = line.TaxOverride is { } tax ? NormalizeAmount(tax) : null,
    };

    private static string? TrimOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
