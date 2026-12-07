using ErrorOr;

namespace Intelibill.Domain.Common;

public static partial class Errors
{
    public static class ShopPurchaseBasis
    {
        public static Error PayableBasisAlreadySwitched =>
            Error.Conflict("SupplierBill.PayableBasisAlreadySwitched", "Supplier bills are already the payable for this shop.");

        public static Error CostBasisAlreadySet =>
            Error.Conflict("SupplierBill.CostBasisAlreadySet", "The inventory cost basis is already set to this value.");

        public static Error EffectiveDateInvalid =>
            Error.Validation("SupplierBill.CostEffectiveDateInvalid", "Choose today or a future date for the inventory cost basis.");

        public static Error RegularShopRequired =>
            Error.Validation("SupplierBill.RegularShopRequired", "A regular GST registration is required to exclude recoverable GST.");
    }
}
