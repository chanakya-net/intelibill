using Intelibill.Domain.Entities;
using ErrorOr;
using Intelibill.Application.Features.Sales.Services;
using Intelibill.Application.Features.Sales.Services.Pricing;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.Sales.Commands.SyncOfflineSales;

internal static partial class OfflineSaleSyncHelpers
{
    /// <summary>
    /// Files the review case for an offline due the customer's credit policy would refuse online.
    /// The message carries amounts only (no customer details beyond the name the case already shows).
    /// </summary>
    internal static void AddCreditPolicyViolation(
        OfflineSalePostingRequest request,
        Customer customer,
        decimal exposureBefore,
        Error refusal,
        List<string> warnings,
        List<ReconciliationIssue> issues)
    {
        var message = string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"Offline due {request.Sale.DueAmount:0.00} for '{customer.Name}' breaks the customer's credit policy ({refusal.Code}): "
            + $"balance before {exposureBefore:0.00}, limit {customer.CreditLimit:0.00}.");
        warnings.Add(message);
        issues.Add(ReconciliationIssue.Create(
            request.ShopId,
            null,
            request.ClientSaleId,
            request.DeviceId,
            ReconciliationIssueType.CustomerVariance,
            "offline_sync.credit_policy_violation",
            message,
            request.RecordedByUserId));
    }

    internal static void AddCustomerVarianceWarnings(
        OfflineSalePostingRequest request,
        OfflineSaleSyncCommand sale,
        Customer? resolvedCustomer,
        List<string> warnings,
        List<ReconciliationIssue> issues)
    {
        if (resolvedCustomer is null)
        {
            return;
        }

        if (!resolvedCustomer.IsActive)
        {
            var message = $"Offline customer '{resolvedCustomer.Name}' is inactive at sync time.";
            warnings.Add(message);
            issues.Add(ReconciliationIssue.Create(
                request.ShopId,
                null,
                request.ClientSaleId,
                request.DeviceId,
                ReconciliationIssueType.CustomerVariance,
                "offline_sync.customer_inactive",
                message,
                request.RecordedByUserId));
        }

        var printedName = NormalizeOptional(sale.CustomerName);
        var printedPhone = NormalizeOptional(sale.CustomerPhone);
        var nameChanged = printedName is not null
            && !string.Equals(printedName, resolvedCustomer.Name, StringComparison.Ordinal);
        var phoneChanged = printedPhone is not null
            && !string.Equals(printedPhone, resolvedCustomer.PhoneNumber, StringComparison.Ordinal);

        if (!nameChanged && !phoneChanged)
        {
            return;
        }

        var changedMessage = "Offline customer details changed at sync time; printed customer details were preserved.";
        warnings.Add(changedMessage);
        issues.Add(ReconciliationIssue.Create(
            request.ShopId,
            null,
            request.ClientSaleId,
            request.DeviceId,
            ReconciliationIssueType.CustomerVariance,
            "offline_sync.customer_changed",
            changedMessage,
            request.RecordedByUserId));
    }

    internal static void AddEconomicVarianceWarnings(
        OfflineSalePostingRequest request,
        IReadOnlyList<ValidatedSaleLine> validatedLines,
        Dictionary<string, OfflineSaleSyncLineCommand> lineByKey,
        List<string> warnings, List<ReconciliationIssue> issues)
    {
        foreach (var validated in validatedLines.Where(v => v.LineType == SaleLineType.Goods))
        {
            if (validated.Command.ClientLineKey is not { } key || !lineByKey.TryGetValue(key, out var frozen))
            {
                continue;
            }

            var cost = SaleEconomicsCalculator.RecordedCost(frozen.Quantity, frozen.CostPrice);
            if (frozen.TaxableAmount < cost)
            {
                Add(
                    "offline_sync.below_recorded_cost",
                    string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"Issued offline invoice retained: net revenue {frozen.TaxableAmount:0.00}, "
                        + $"recorded cost {cost:0.00}, loss {cost - frozen.TaxableAmount:0.00}."));
            }

            if (frozen.CostPrice != validated.Batch!.CostPrice)
            {
                Add(
                    "offline_sync.recorded_cost_variance",
                    "Current recorded batch cost differs from the frozen invoice cost; the issued cost snapshot was preserved.");
            }

            void Add(string code, string message)
            {
                warnings.Add(message);
                issues.Add(ReconciliationIssue.Create(request.ShopId, null, request.ClientSaleId, request.DeviceId,
                    ReconciliationIssueType.PricingVariance, code, message, request.RecordedByUserId,
                    validated.Item!.Id, validated.Batch!.Id));
            }
        }
    }

    internal static void AddPricingVarianceWarnings(
        OfflineSalePostingRequest request,
        IReadOnlyList<ValidatedSaleLine> validatedLines,
        Dictionary<string, OfflineSaleSyncLineCommand> lineByKey,
        List<string> warnings,
        List<ReconciliationIssue> issues)
    {
        foreach (var validated in validatedLines)
        {
            if (validated.LineType == SaleLineType.Service)
            {
                continue;
            }

            if (!validated.HasPriceMismatch)
            {
                continue;
            }

            var printedLine = !string.IsNullOrWhiteSpace(validated.Command.ClientLineKey)
                && lineByKey.TryGetValue(validated.Command.ClientLineKey, out var line)
                    ? line
                    : null;
            var printedPrice = printedLine?.SalesPrice ?? validated.Command.SalesPrice;
            var message =
                $"Offline price variance for item '{validated.Item!.Name}' batch '{validated.Batch!.BatchNumber}': "
                + $"printed {printedPrice}, current {validated.Batch!.SalesPrice}.";
            warnings.Add(message);
            issues.Add(ReconciliationIssue.Create(
                request.ShopId,
                null,
                request.ClientSaleId,
                request.DeviceId,
                ReconciliationIssueType.PricingVariance,
                "offline_sync.pricing_variance",
                message,
                request.RecordedByUserId,
                validated.Item!.Id,
                validated.Batch!.Id));
        }
    }

    internal static void AddDiscountVarianceWarnings(
        OfflineSalePostingRequest request,
        OfflineSaleSyncCommand sale,
        IEnumerable<OfflineSaleSyncLineCommand> lines,
        IReadOnlyDictionary<Guid, DiscountRule> activeDiscountRulesById,
        List<string> warnings,
        List<ReconciliationIssue> issues)
    {
        if (sale.ConfiguredSaleRuleId.HasValue
            && IsSaleDiscountRuleVariance(sale, activeDiscountRulesById))
        {
            var message = "Offline sale discount rule changed at sync time; printed sale discount was preserved.";
            warnings.Add(message);
            issues.Add(ReconciliationIssue.Create(
                request.ShopId,
                null,
                request.ClientSaleId,
                request.DeviceId,
                ReconciliationIssueType.DiscountVariance,
                "offline_sync.discount_variance",
                message,
                request.RecordedByUserId));
        }

        foreach (var line in lines)
        {
            if (line.IsServiceLine)
            {
                continue;
            }

            if (!line.ConfiguredBatchRuleId.HasValue
                || !IsBatchDiscountRuleVariance(line, activeDiscountRulesById))
            {
                continue;
            }

            var message = $"Offline item discount rule changed for batch '{line.BatchNumber}'; printed item discount was preserved.";
            warnings.Add(message);
            issues.Add(ReconciliationIssue.Create(
                request.ShopId,
                null,
                request.ClientSaleId,
                request.DeviceId,
                ReconciliationIssueType.DiscountVariance,
                "offline_sync.discount_variance",
                message,
                request.RecordedByUserId,
                inventoryBatchId: line.InventoryBatchId));
        }
    }

    internal static void AddValidationVarianceIssues(
        OfflineSalePostingRequest request,
        IEnumerable<string> validationWarnings,
        List<ReconciliationIssue> issues)
    {
        foreach (var warning in validationWarnings)
        {
            if (warning.StartsWith("Price mismatch", StringComparison.Ordinal))
            {
                continue;
            }

            issues.Add(ReconciliationIssue.Create(
                request.ShopId,
                null,
                request.ClientSaleId,
                request.DeviceId,
                ReconciliationIssueType.ValidationConflict,
                "offline_sync.validation_variance",
                warning,
                request.RecordedByUserId));
        }
    }
}
