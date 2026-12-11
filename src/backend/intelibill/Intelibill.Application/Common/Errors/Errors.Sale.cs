using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    private static string DecimalPlaces(int scale) => scale switch
    {
        0 => "whole numbers only",
        1 => "at most 1 decimal place",
        _ => $"at most {scale} decimal places",
    };

    public static class Sale
    {
        public static Error ItemsRequired =>
            Error.Validation("Sale.ItemsRequired", "At least one sale item is required.");

        public static Error ItemNotFound(string barcode) =>
            Error.NotFound("Sale.ItemNotFound", $"Item with barcode '{barcode}' was not found.");

        public static Error ItemInactive(string barcode) =>
            Error.Validation("Sale.ItemInactive", $"Item with barcode '{barcode}' is inactive.");

        public static Error BatchNotFound(string barcode, string batchNumber) =>
            Error.NotFound("Sale.BatchNotFound", $"Batch '{batchNumber}' for item with barcode '{barcode}' was not found.");

        public static Error BatchVoided(string barcode, string batchNumber) =>
            Error.Validation("Sale.BatchVoided", $"Batch '{batchNumber}' for item with barcode '{barcode}' is voided.");

        public static Error InsufficientStock(string barcode, string batchNumber) =>
            Error.Validation("Sale.InsufficientStock", $"Insufficient stock in batch '{batchNumber}' for item with barcode '{barcode}'.");

        public static Error InventoryAggregateNotFound(string barcode) =>
            Error.NotFound("Sale.InventoryAggregateNotFound", $"Inventory aggregate not found for item with barcode '{barcode}'.");

        public static Error InvalidTaxRatePercent =>
            Error.Validation("Sale.InvalidTaxRatePercent", "Tax rate must be between 0 and 100 with up to 2 decimal places.");

        public static Error InvalidHsnCode =>
            Error.Validation("Sale.InvalidHsnCode", "HSN or SAC code must be 4, 6 or 8 digits.");

        public static Error HsnCodeMismatch =>
            Error.Conflict(
                "Sale.HsnCodeMismatch",
                "A line's HSN or SAC code does not match its item or service. Refresh and try again.");

        public static Error TaxProfileChanged =>
            Error.Conflict(
                "Sale.TaxProfileChanged",
                "The shop's tax profile has changed. Refresh checkout and review the updated totals before confirming.");

        public static Error GstReviewRequired =>
            Error.Conflict(
                "Sale.GstReviewRequired",
                "One or more items in this cart need GST review before billing. Review and approve them in Shop Setup.");

        public static Error ServiceNotFound =>
            Error.NotFound("Sale.ServiceNotFound", "Service was not found.");

        public static Error ServiceInactive =>
            Error.Validation("Sale.ServiceInactive", "Service is inactive.");

        public static Error ServiceDiscountNotSupported =>
            Error.Validation("Sale.ServiceDiscountNotSupported", "Service line discounts are not supported.");

        public static Error InvalidLineType =>
            Error.Validation("Sale.InvalidLineType", "Sale line type is invalid.");

        public static Error PaidAmountInvalid =>
            Error.Validation("Sale.PaidAmountInvalid", "Paid amount cannot be negative.");

        public static Error DueAmountInvalid =>
            Error.Validation("Sale.DueAmountInvalid", "Due amount cannot be negative.");

        public static Error CreditNoteAppliedAmountInvalid =>
            Error.Validation("Sale.CreditNoteAppliedAmountInvalid", "Credit note applied amount cannot be negative.");

        public static Error CreditNoteRedemptionsSplitMismatch =>
            Error.Validation("Sale.CreditNoteRedemptionsSplitMismatch", "Credit note redemption amount must match the applied amount.");

        public static Error CreditNoteRedemptionConflict =>
            Error.Conflict("Sale.CreditNoteRedemptionConflict", "Credit note was modified concurrently. Please retry the sale.");

        public static Error CreditNoteRedemptionCodeRequired =>
            Error.Validation("Sale.CreditNoteRedemptionCodeRequired", "Credit note code is required.");

        public static Error CreditNoteRedemptionAmountInvalid =>
            Error.Validation("Sale.CreditNoteRedemptionAmountInvalid", "Credit note redemption amount must be greater than zero.");

        public static Error CreditNoteRedemptionDuplicateCode =>
            Error.Validation("Sale.CreditNoteRedemptionDuplicateCode", "Duplicate credit note codes are not allowed.");

        public static Error CreditNoteCodeRequired =>
            Error.Validation("Sale.CreditNoteCodeRequired", "Credit note code is required when a credit note amount is applied.");

        public static Error CreditRequiresDueAmount =>
            Error.Validation("Sale.CreditRequiresDueAmount", "Credit sale must include a due amount greater than zero.");

        public static Error CustomerIdentityRequiredForDue =>
            Error.Validation(
                "Sale.CustomerIdentityRequiredForDue",
                "Customer id or customer phone is required when due amount is greater than zero.");

        public static Error IdempotencyKeyRequired =>
            Error.Validation("Sale.IdempotencyKeyRequired", "Idempotency key is required.");

        public static Error IdempotencyKeyTooLong =>
            Error.Validation("Sale.IdempotencyKeyTooLong", "Idempotency key must be 128 characters or less.");

        public static Error IdempotencyConflict =>
            Error.Conflict("Sale.IdempotencyConflict", "Idempotency key has already been used with different request content.");

        public static Error IdempotencyKeyNotFound =>
            Error.NotFound("Sale.IdempotencyKeyNotFound", "No committed sale was found for this checkout.");

        public static Error OfflineSalesRequired =>
            Error.Validation("Sale.OfflineSalesRequired", "At least one offline sale is required.");

        public static Error OfflineBatchLimitExceeded =>
            Error.Validation("Sale.OfflineBatchLimitExceeded", "Offline sale sync supports up to 50 sales per request.");

        public static Error ClientSaleIdRequired =>
            Error.Validation("Sale.ClientSaleIdRequired", "Client sale id is required.");

        public static Error ClientSaleIdTooLong =>
            Error.Validation("Sale.ClientSaleIdTooLong", "Client sale id must be 120 characters or less.");

        public static Error InvoiceNumberRequired =>
            Error.Validation("Sale.InvoiceNumberRequired", "Invoice number is required.");

        public static Error InvoiceNumberTooLong =>
            Error.Validation("Sale.InvoiceNumberTooLong", "Invoice number must be 40 characters or less.");

        public static Error InvoiceNumberAlreadyUsed =>
            Error.Conflict("Sale.InvoiceNumberAlreadyUsed", "Invoice number is already used for another sale.");

        public static Error InvoiceLeaseNotFound =>
            Error.Validation("Sale.InvoiceLeaseNotFound", "Invoice number is not reserved for this device.");

        public static Error PaidAndDueAmountMismatch =>
            Error.Validation("Sale.PaidAndDueAmountMismatch", "Paid amount and due amount must match sale total.");

        public static Error TotalAmountInvalid =>
            Error.Validation("Sale.TotalAmountInvalid", "Total amount cannot be negative.");

        public static Error TotalTaxAmountInvalid =>
            Error.Validation("Sale.TotalTaxAmountInvalid", "Total tax amount cannot be negative.");

        public static Error SubtotalBeforeDiscountInvalid =>
            Error.Validation("Sale.SubtotalBeforeDiscountInvalid", "Subtotal before discount cannot be negative.");

        public static Error TotalBeforeDiscountInvalid =>
            Error.Validation("Sale.TotalBeforeDiscountInvalid", "Total before discount cannot be negative.");

        public static Error TotalDiscountAmountInvalid =>
            Error.Validation("Sale.TotalDiscountAmountInvalid", "Total discount amount cannot be negative.");

        public static Error BarcodeRequired =>
            Error.Validation("Sale.BarcodeRequired", "Barcode is required.");

        public static Error BatchNumberRequired =>
            Error.Validation("Sale.BatchNumberRequired", "Batch number is required.");

        public static Error ItemNameRequired =>
            Error.Validation("Sale.ItemNameRequired", "Item name is required.");

        public static Error InventoryBatchIdRequired =>
            Error.Validation("Sale.InventoryBatchIdRequired", "Inventory batch id is required.");

        public static Error ServiceIdRequired =>
            Error.Validation("Sale.ServiceIdRequired", "Service id is required for service lines.");
        public static Error QuantityPrecisionExceeded(string barcode, string unit, int scale) =>
            Error.Validation(
                "Sale.QuantityPrecisionExceeded",
                $"Quantity for '{barcode}' is sold in {unit} and allows {DecimalPlaces(scale)}.");

        public static Error FrozenReceiptRequiresUnregisteredLease =>
            Error.Validation("Sale.FrozenReceiptRequiresUnregisteredLease",
                "A frozen offline receipt requires an invoice lease issued to an unregistered seller.");

        public static Error OfflineLineQuantityMustBePositive =>
            Error.Validation("Sale.QuantityMustBePositive", "Quantity must be greater than zero.");

        public static Error OfflineLineAmountsInvalid =>
            Error.Validation("Sale.LineAmountsInvalid", "Line amounts cannot be negative.");

        public static Error OfflineArithmeticMismatch =>
            Error.Validation(
                "Sale.OfflineArithmeticMismatch",
                "Offline invoice amounts do not reconcile with its own prices, quantities, discounts and taxes; it was held for review.");

        public static Error OfflineCalculationVersionUnsupported =>
            Error.Validation(
                "Sale.OfflineCalculationVersionUnsupported",
                "Offline invoice uses a calculation version this server does not support; it was held for review.");

        public static Error OfflineTextInvalid =>
            Error.Validation("Sale.OfflineTextInvalid", "The offline sale contains a character that cannot be stored.");

        public static Error CreditCustomerNotFound =>
            Error.NotFound("Sale.CreditCustomerNotFound", "Registered customer was not found for this credit or due sale.");

        public static Error CustomerIdentityMismatch =>
            Error.Validation("Sale.CustomerIdentityMismatch", "Customer id and customer phone refer to different customers.");

        public static Error NotFound(Guid saleId) =>
            Error.NotFound("Sale.NotFound", $"Sale '{saleId}' was not found.");

        public static Error ReturnItemsRequired =>
            Error.Validation("SaleReturn.ItemsRequired", "At least one return item is required.");

        public static Error ReturnQuantityMustBePositive(Guid saleItemId) =>
            Error.Validation(
                "SaleReturn.QuantityMustBePositive",
                $"Return quantity for sale item '{saleItemId}' must be greater than zero.");

        public static Error ReturnQuantityPrecisionExceeded(string lineName, int scale) =>
            Error.Validation(
                "SaleReturn.QuantityPrecisionExceeded",
                $"Return quantity for '{lineName}' allows {DecimalPlaces(scale)}.");

        public static Error ReturnDuplicateSaleItem(Guid saleItemId) =>
            Error.Validation("SaleReturn.DuplicateSaleItem", $"Sale item '{saleItemId}' appears more than once in the return request.");

        public static Error ReturnSourceIneligible =>
            Error.Conflict("SaleReturn.SourceIneligible", "This sale is not eligible for a return under the current shop restrictions.");

        public static Error ReturnSaleItemNotFound(Guid saleItemId) =>
            Error.Validation("SaleReturn.SaleItemNotFound", $"Sale item '{saleItemId}' does not belong to this sale.");

        public static Error ReturnLineTypeMismatch(Guid saleItemId) =>
            Error.Validation(
                "SaleReturn.LineTypeMismatch",
                $"Return line type for sale item '{saleItemId}' does not match original sale line type.");

        public static Error ReturnServiceMustBeRefundOnly(Guid saleItemId) =>
            Error.Validation("SaleReturn.ServiceRefundOnly", $"Service sale item '{saleItemId}' supports refund-only returns.");

        public static Error ReturnGoodsConditionInvalid(Guid saleItemId) =>
            Error.Validation(
                "SaleReturn.GoodsConditionInvalid",
                $"Goods sale item '{saleItemId}' must be marked as restockable or wastage.");

        public static Error ReturnNotFound(Guid saleReturnId) =>
            Error.NotFound("SaleReturn.NotFound", $"Sale return '{saleReturnId}' was not found.");

        public static Error ReturnAlreadyVoided =>
            Error.Validation("SaleReturn.AlreadyVoided", "Sale return is already voided.");

        public static Error ReturnVoidReasonRequired =>
            Error.Validation("SaleReturn.VoidReasonRequired", "Void reason is required.");

        public static Error ReturnVoidInsufficientStock =>
            Error.Conflict("SaleReturn.VoidInsufficientStock", "Void would make returned stock negative.");

        public static Error ReturnQuantityExceedsRemaining(Guid saleItemId, decimal remainingQuantity) =>
            Error.Validation(
                "SaleReturn.QuantityExceedsRemaining",
                $"Return quantity for sale item '{saleItemId}' exceeds remaining returnable quantity '{remainingQuantity}'.");

        public static Error ReturnBatchNotFound(Guid batchId) =>
            Error.Validation("SaleReturn.BatchNotFound", $"Original batch '{batchId}' was not found for this sale item.");

        public static Error ReturnBatchVoided(string batchNumber) =>
            Error.Validation("SaleReturn.BatchVoided", $"Restockable return is blocked because original batch '{batchNumber}' is voided.");

        public static Error ReturnBatchExpired(string batchNumber) =>
            Error.Validation(
                "SaleReturn.BatchExpired",
                $"Restockable return is blocked because original batch '{batchNumber}' is expired.");

        public static Error ReturnForbidden =>
            Error.Forbidden("SaleReturn.Forbidden", "Only owners and managers can record sale returns.");

        public static Error ReturnPayoutDestinationRequired =>
            Error.Validation(
                "SaleReturn.PayoutDestinationRequired",
                "Payout destination is required when payout amount is greater than zero.");

        public static Error ReturnPayoutDestinationInvalid =>
            Error.Validation("SaleReturn.PayoutDestinationInvalid", "Return payout destination must be a recognised value.");

        public static Error ReturnCustomerDueNotSupported =>
            Error.Validation("SaleReturn.CustomerDueNotSupported", "Customer due returns are not supported yet.");

        public static Error ReturnNoteRequired(string reason) =>
            Error.Validation("SaleReturn.NoteRequired", $"Return line note is required for {reason}.");

        public static Error ReturnDueOverrideReasonRequired =>
            Error.Validation(
                "SaleReturn.DueOverrideReasonRequired",
                "Due override reason is required when payout happens while customer due remains.");

        public static Error ReturnDueReductionExceedsOutstandingDue =>
            Error.Validation("SaleReturn.DueReductionExceedsOutstandingDue", "Due reduction cannot exceed current outstanding due.");

        public static Error ReturnAccountingPolicyUnsupported(Guid saleItemId) =>
            Error.Validation(
                "SaleReturn.AccountingPolicyUnsupported",
                $"The refund for sale item '{saleItemId}' cannot be classified for tax under the shop's return accounting policy: "
                + "the returned share has no paid value to apportion. Approve a zero refund or review the sale.");

        public static Error ReturnRefundOverrideReasonRequired =>
            Error.Validation(
                "SaleReturn.RefundOverrideReasonRequired",
                "Refund override reason is required when approving a refund above the discounted paid amount.");

        public static Error ReturnSaleBusy =>
            Error.Conflict("SaleReturn.SaleBusy", "Another return or void on this sale is in progress. Refresh the sale and try again.");

        public static Error ReturnConcurrentChange =>
            Error.Conflict(
                "SaleReturn.ConcurrentChange",
                "Stock for this sale changed while the return was being saved. Refresh the sale and try again.");

        public static Error ReturnCreditNoteHasRedemptions =>
            Error.Conflict("SaleReturn.CreditNoteHasRedemptions", "Cannot void return because its credit note has already been redeemed.");

        public static Error ReturnInventoryAggregateNotFound(Guid itemId) =>
            Error.NotFound("SaleReturn.InventoryAggregateNotFound", $"Inventory aggregate was not found for item '{itemId}'.");

        public static Error InvalidPricingInput(Guid inventoryBatchId) =>
            Error.Validation("SalePricing.InvalidInput", $"Invalid pricing input for batch '{inventoryBatchId}'.");

        public static Error QuantityMustBePositive(Guid inventoryBatchId) =>
            Error.Validation("SalePricing.QuantityMustBePositive", $"Quantity for batch '{inventoryBatchId}' must be greater than zero.");

        public static Error InvalidDiscount(Guid inventoryBatchId) =>
            Error.Validation("SalePricing.InvalidDiscount", $"Invalid discount input for batch '{inventoryBatchId}'.");

        public static Error BelowRecordedCost(string code, Guid batchId, decimal netRevenue, decimal recordedCost) =>
            Error.Validation(
                code,
                FormattableString.Invariant(
                    $"Batch '{batchId}': requested net revenue {netRevenue:0.00}, recorded cost {recordedCost:0.00}, loss {Math.Max(
                        0m,
                        recordedCost - netRevenue):0.00}. Reduce the discount or increase the net price."));

        public static Error ItemDiscountWouldBeBelowCost(Guid inventoryBatchId) =>
            Error.Validation("SalePricing.ItemDiscountBelowCost", $"Item discount would make batch '{inventoryBatchId}' sell below cost.");

        public static Error LineWouldBeBelowCost(Guid inventoryBatchId) =>
            Error.Validation("SalePricing.BelowCost", $"Pricing would make batch '{inventoryBatchId}' sell below cost.");

        public static readonly Error SaleDiscountWouldBeBelowCost =
            Error.Validation("SalePricing.SaleDiscountBelowCost", "Sale discount would make one or more lines sell below cost.");

        public static readonly Error NoEligibleLinesForSaleDiscount =
            Error.Validation("SalePricing.NoEligibleLines", "No eligible lines available for sale-level discount.");

        public static readonly Error InvalidSaleDiscount =
            Error.Validation("SalePricing.InvalidSaleDiscount", "Invalid sale discount input.");
    }
}
