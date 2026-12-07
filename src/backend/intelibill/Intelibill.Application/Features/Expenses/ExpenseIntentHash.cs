using Intelibill.Application.Common.Operations;
using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Domain.Common;

namespace Intelibill.Application.Features.Expenses;

internal static class ExpenseIntentHash
{
    internal static string Compute<T>(T originalPayload, ExpenseGstRequest? gst) where T : notnull =>
        gst is null
            ? FinancialOperationHasher.Compute(originalPayload)
            : FinancialOperationHasher.Compute(new { Expense = originalPayload, Gst = NormalizeGst(gst) });

    private static ExpenseGstRequest NormalizeGst(ExpenseGstRequest gst) =>
        gst with
        {
            SupplierName = TrimOptional(gst.SupplierName),
            SupplierGstin = Gstin.Normalize(gst.SupplierGstin),
            SupplierStateCode = TrimOptional(gst.SupplierStateCode),
            BillNumber = gst.BillNumber?.Trim()!,
            HsnSac = gst.HsnSac?.Trim()!,
            PlaceOfSupplyStateCode = TrimOptional(gst.PlaceOfSupplyStateCode),
            TaxableValue = FinancialOperationHasher.NormalizeAmount(gst.TaxableValue),
            RatePercent = FinancialOperationHasher.NormalizeAmount(gst.RatePercent),
            CessRatePercent = FinancialOperationHasher.NormalizeAmount(gst.CessRatePercent),
            TaxOverride = gst.TaxOverride is { } tax ? FinancialOperationHasher.NormalizeAmount(tax) : null,
            ExternalSelfInvoiceNumber = TrimOptional(gst.ExternalSelfInvoiceNumber),
        };

    private static string? TrimOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
