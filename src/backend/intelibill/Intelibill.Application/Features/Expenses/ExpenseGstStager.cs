using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Features.Expenses.DTOs;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using BillErrors = Intelibill.Domain.Common.Errors.SupplierBill;
using GstErrors = Intelibill.Domain.Common.Errors.Expense;

namespace Intelibill.Application.Features.Expenses;

public sealed class ExpenseGstStager(
    IShopRepository shops,
    ISupplierRepository suppliers,
    IExpenseGstRepository details,
    IGstInwardLineRepository inwardLines)
{
#pragma warning disable CA1062 // An explicit null guard on expense and reporting would change exception behavior.
    public async Task<ErrorOr<ExpenseGstDetail?>> BuildAsync(
        Expense expense,
        ExpenseGstRequest? request,
        InwardGstReporting reporting,
        CancellationToken ct)
    {
        if (request is null)
        {
            return (ExpenseGstDetail?)null;
        }

        var shop = await shops.GetCurrentForSetupAsync(expense.ShopId, ct);
        if (shop is null || string.IsNullOrWhiteSpace(shop.StateCode))
        {
            return BillErrors.RecipientProfileInvalid;
        }

        var resolved = await ResolveSupplierAsync(expense.ShopId, request, ct);
        if (resolved.IsError)
        {
            return resolved.Errors;
        }

        var input = CreateInput(resolved.Value, shop, shop.StateCode);
        if (input.IsError)
        {
            return input.Errors;
        }

        var month = reporting.For(input.Value.RecipientGstin);
        if (month.IsError)
        {
            return month.Errors;
        }

        var detail = ExpenseGstDetail.Record(expense, input.Value, month.Value, expense.CreatedAt);
        return detail.IsError ? detail.Errors : detail.Value;
    }
#pragma warning restore CA1062

    public async Task StageAsync(ExpenseGstDetail? detail, CancellationToken ct)
    {
        if (detail is null)
        {
            return;
        }

        await details.AddAsync(detail, ct);
        await inwardLines.AddRangeAsync([GstInwardLineProjector.ForExpense(detail)], ct);
    }

    internal async Task<ErrorOr<GstInwardLine?>> LoadReversalSourceAsync(
        Expense original,
        string? operationKey,
        CancellationToken ct)
    {
        var detail = await details.GetAsync(original.ShopId, original.Id, ct);
        if (detail is null)
        {
            return (GstInwardLine?)null;
        }

        if (string.IsNullOrWhiteSpace(operationKey))
        {
            return Errors.Expense.GstOperationKeyRequired;
        }

        var row = await details.GetOriginalInwardLineAsync(original.ShopId, original.Id, ct);
        return row is null ? Errors.Expense.GstProjectionMissing : row;
    }

    internal async Task StageReversalAsync(
        GstInwardLine? source,
        Expense replacement,
        CancellationToken ct)
    {
        if (source is null)
        {
            return;
        }

        var reversal = GstInwardLineProjector.ForReversal(
            [source], source.BookingDate, source.GetReturnMonth(), replacement.ActorUserId, replacement.CreatedAt);
        await inwardLines.AddRangeAsync(reversal, ct);
    }

    private async Task<ErrorOr<ExpenseGstRequest>> ResolveSupplierAsync(
        Guid shopId,
        ExpenseGstRequest request,
        CancellationToken ct)
    {
        if (request.SupplierId is not { } supplierId)
        {
            return request;
        }

        var supplier = await suppliers.GetCurrentForEditAsync(shopId, supplierId, ct);
        if (supplier is null)
        {
            return Errors.Supplier.SupplierNotFound;
        }

        if (supplier.IsSystem)
        {
            return BillErrors.SystemSupplierNotAllowed;
        }

        return request with
        {
            SupplierName = supplier.LegalName ?? supplier.Name,
            SupplierGstin = supplier.Gstin,
            SupplierStateCode = supplier.StateCode,
            SupplierRegistrationType = supplier.RegistrationType,
        };
    }

    private static ErrorOr<ExpenseGstInput> CreateInput(ExpenseGstRequest request, Shop shop, string shopStateCode)
    {
        var supplierGstin = Domain.Common.Gstin.Normalize(request.SupplierGstin);
        var supplierType = request.SupplierRegistrationType
            ?? (supplierGstin is null ? SupplierRegistrationType.Unregistered : SupplierRegistrationType.Regular);
        var supplierState = request.SupplierStateCode?.Trim();
        if (string.IsNullOrEmpty(supplierState) && Domain.Common.Gstin.IsValid(supplierGstin))
        {
            supplierState = Domain.Common.Gstin.StateCodeOf(supplierGstin!);
        }

        var placeOfSupply = string.IsNullOrWhiteSpace(request.PlaceOfSupplyStateCode)
            ? shopStateCode
            : request.PlaceOfSupplyStateCode.Trim();
        var tax = CalculateTax(request, supplierState != placeOfSupply, placeOfSupply);
        if (tax.IsError)
        {
            return tax.Errors;
        }

        return new ExpenseGstInput(
            request.SupplierId,
            request.SupplierName ?? string.Empty,
            supplierGstin,
            supplierState,
            supplierType,
            request.BillNumber,
            request.BillDate,
            request.HsnSac,
            shop.TaxRegime,
            shop.GstNumber,
            shopStateCode,
            placeOfSupply,
            request.ReverseCharge,
            request.SupplyClass,
            request.TaxableValue,
            request.RatePercent,
            request.CessRatePercent,
            tax.Value,
            request.ItcEligibility,
            request.ItcNature,
            request.ExternalSelfInvoiceNumber,
            request.ExternalSelfInvoiceDate);
    }

    private static ErrorOr<GstInwardTaxAmounts> CalculateTax(ExpenseGstRequest request, bool interstate, string? placeOfSupply)
    {
        if (request.TaxableValue is < 0m or > SupplierBill.MaxAmount)
        {
            return GstErrors.GstDetailInvalid;
        }

        if (request.RatePercent is < 0m or > 100m || request.CessRatePercent is < 0m or > 999.99m)
        {
            return BillErrors.RateInvalid;
        }

        var computed = RoundTax(request.TaxableValue, request.RatePercent);
        if (request.TaxOverride is { } overridden && (overridden < 0m || overridden > computed + 1m || overridden < computed - 1m))
        {
            return BillErrors.TaxOverrideOutOfTolerance;
        }

        var isUtgst = Domain.Common.GstStateCodes.Find(placeOfSupply)?.IsUnionTerritoryWithoutLegislature == true;
        var components = GstComponentSplitter.SplitTax(
            request.TaxableValue, request.RatePercent, request.TaxOverride ?? computed, interstate, isUtgst);
        var cess = RoundTax(request.TaxableValue, request.CessRatePercent);
        return interstate
            ? new GstInwardTaxAmounts(components[0].Amount, 0m, 0m, cess)
            : new GstInwardTaxAmounts(0m, components[0].Amount, components[1].Amount, cess);
    }

    private static decimal RoundTax(decimal taxable, decimal rate) =>
        decimal.Round(taxable * rate / 100m, 2, MidpointRounding.AwayFromZero);
}
