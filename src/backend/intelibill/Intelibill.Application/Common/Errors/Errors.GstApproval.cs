using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class GstApproval
    {
        public static Error ConversionNotActive =>
            Error.Conflict(
                "GstApproval.ConversionNotActive",
                "This shop must have a committed GST-registered tax profile before approving sellables for GST.");

        public static Error ActivationRevisionMismatch =>
            Error.Conflict(
                "GstApproval.ActivationRevisionMismatch",
                "The shop's tax profile revision changed. Refresh and review the sellable again.");

        public static Error SellableVersionConflict =>
            Error.Conflict(
                "GstApproval.SellableVersionConflict",
                "This product, service or lot changed while you were reviewing it. Refresh and confirm again.");

        public static Error LotNotFound =>
            Error.NotFound(
                "GstApproval.LotNotFound",
                "One or more selected stock lots were not found for this product.");

        public static Error TaxRateNotAllowedForComposition =>
            Error.Validation(
                "GstApproval.TaxRateNotAllowedForComposition",
                "Composition sellers cannot collect GST on sales; set the tax rate to 0%.");

        public static Error InvalidTaxRate =>
            Error.Validation(
                "GstApproval.InvalidTaxRate",
                "Tax rate must be between 0 and 100 with up to 2 decimal places.");

        public static Error InvalidHsnCode =>
            Error.Validation(
                "GstApproval.InvalidHsnCode",
                "HSN or SAC code must be 4, 6 or 8 digits.");

        public static Error HsnInsufficientDigits(int minDigits) =>
            Error.Validation(
                "GstApproval.HsnInsufficientDigits",
                $"This shop's GST profile requires an HSN or SAC code of at least {minDigits} digits.");

        public static Error SupplyClassRequiredForZeroRate =>
            Error.Validation(
                "GstApproval.SupplyClassRequiredForZeroRate",
                "A 0% GST rate requires an explicit Nil-rated, Exempt or Non-GST supply class.");

        public static Error SupplyClassRequiresZeroRate =>
            Error.Validation(
                "GstApproval.SupplyClassRequiresZeroRate",
                "Nil-rated, Exempt and Non-GST supplies must have a 0% GST rate.");

        public static Error InvalidSellingPrice =>
            Error.Validation(
                "GstApproval.InvalidSellingPrice",
                "Selling price must be zero or greater.");
    }
}
