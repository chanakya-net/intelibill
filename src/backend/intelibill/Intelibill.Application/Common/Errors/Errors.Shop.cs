using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class Shop
    {
        public static Error NameRequired =>
            Error.Validation("Shop.NameRequired", "Shop name is required.");

        public static Error AddressRequired =>
            Error.Validation("Shop.AddressRequired", "Shop address is required.");

        public static Error CityRequired =>
            Error.Validation("Shop.CityRequired", "Shop city is required.");

        public static Error StateRequired =>
            Error.Validation("Shop.StateRequired", "Shop state is required.");

        public static Error PincodeRequired =>
            Error.Validation("Shop.PincodeRequired", "Shop pincode is required.");

        public static Error GstNumberInvalid =>
            Error.Validation("Shop.GstNumberInvalid", "GST number must be a valid Indian GSTIN.");

        public static Error GstLookupInvalidGstin =>
            Error.Validation("Shop.GstLookupInvalidGstin", "Enter a valid Indian GSTIN.");

        public static Error GstLookupNotFound =>
            Error.NotFound("Shop.GstLookupNotFound", "No GST registration was found for this GSTIN.");

        public static Error GstLookupUnavailable =>
            Error.Failure("Shop.GstLookupUnavailable", "GST lookup is currently unavailable.");

        public static Error GstLookupExpired =>
            Error.Conflict("Shop.GstLookupExpired", "Look up this GSTIN again or continue with manual entry.");

        public static Error UserNotFound =>
            Error.NotFound("Shop.UserNotFound", "The user was not found.");

        public static Error MembershipNotFound =>
            Error.Forbidden("Shop.MembershipNotFound", "You do not have access to this shop.");

        public static Error ShopNotFound =>
            Error.NotFound("Shop.ShopNotFound", "The shop was not found.");

        public static Error UserIsNotOwner =>
            Error.Forbidden("Shop.UserIsNotOwner", "Only the shop owner can update shop details.");

        public static Error UserIsNotOwnerForSwitch =>
            Error.Forbidden("Shop.UserIsNotOwnerForSwitch", "Only the shop owner can change the active shop.");

        public static Error ActiveShopNotSelected =>
            Error.Validation("Shop.ActiveShopNotSelected", "No active shop is selected for this session.");

        public static Error SelectExistingShop =>
            Error.Conflict("Shop.SelectExistingShop", "Select an existing shop or contact support before creating another shop.");

        public static Error IfscCodeInvalid =>
            Error.Validation("Shop.IfscCodeInvalid", "IFSC code must be a valid Indian bank IFSC code.");

        public static Error BankAccountTypeInvalid =>
            Error.Validation("Shop.BankAccountTypeInvalid", "Bank account type must be Savings or Current.");

        public static Error AccessDenied =>
            Error.Forbidden("Shop.AccessDenied", "You do not have access to this shop.");

        public static Error PermissionDenied =>
            Error.Forbidden("Shop.PermissionDenied", "Only owners or managers can change discount rules.");
    }
}
