using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class Item
    {
        public static Error NameRequired =>
            Error.Validation("Item.NameRequired", "Item name is required.");

        public static Error BarcodeRequired =>
            Error.Validation("Item.BarcodeRequired", "Barcode is required.");

        public static Error UomRequired =>
            Error.Validation("Item.UomRequired", "UOM is required.");

        public static Error QuantityScaleInvalid =>
            Error.Validation("Item.QuantityScaleInvalid", "Quantity decimal places must be between 0 and 3.");

        public static Error QuantityScaleMismatch =>
            Error.Validation("Item.QuantityScaleMismatch", "Quantity decimal places do not match the selected unit.");

        public static Error HsnCodeInvalid =>
            Error.Validation("Item.HsnCodeInvalid", "HSN or SAC code must be 4, 6 or 8 digits.");

        public static Error SupplyClassInvalid =>
            Error.Validation("Item.SupplyClassInvalid", "Choose a valid GST supply class.");

        public static Error SupplyClassRateMismatch =>
            Error.Validation(
                "Item.SupplyClassRateMismatch",
                "A nil-rated, exempt or non-GST item must have a 0% GST rate.");

        public static Error BarcodeAlreadyExists =>
            Error.Conflict("Item.BarcodeAlreadyExists", "An item with this barcode already exists in the active shop.");

        public static Error NameAlreadyExists =>
            Error.Conflict("Item.NameAlreadyExists", "An item with this name already exists in the active shop.");

        public static Error BarcodeGenerationFailed =>
            Error.Unexpected("Item.BarcodeGenerationFailed", "Unable to generate a unique item barcode.");

        public static Error UserIsNotOwnerOrManager =>
            Error.Forbidden("Item.UserIsNotOwnerOrManager", "Only owner or manager can add items.");

        public static Error ItemNotFound =>
            Error.NotFound("Item.ItemNotFound", "Item not found.");

        public static Error BarcodeLabelItemsRequired =>
            Error.Validation("Item.BarcodeLabelItemsRequired", "At least one item is required for barcode label printing.");

        public static Error BarcodeLabelItemIdRequired =>
            Error.Validation("Item.BarcodeLabelItemIdRequired", "Item id is required for barcode label printing.");

        public static Error BarcodeLabelQuantityInvalid =>
            Error.Validation("Item.BarcodeLabelQuantityInvalid", "Label quantity must be greater than zero.");

        public static Error BarcodeLabelQuantityLimitExceeded(int maxQuantity) =>
            Error.Validation("Item.BarcodeLabelQuantityLimitExceeded", $"Total label quantity cannot exceed {maxQuantity}.");

        public static Error BarcodeLabelItemNotFound(Guid itemId) =>
            Error.Validation("Item.BarcodeLabelItemNotFound", $"Item '{itemId}' was not found in the active shop.");

        public static Error BarcodeLabelBatchNotFound(Guid itemId, Guid batchId) =>
            Error.Validation("Item.BarcodeLabelBatchNotFound", $"Batch '{batchId}' for item '{itemId}' was not found in the active shop.");
    }
}
