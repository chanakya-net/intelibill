namespace Intelibill.Application.Common.Audit;

public static partial class AuditActions
{
    public const string UserRegistered = "User.Registered";
    public const string UserSignedIn = "User.SignedIn";
    public const string UserSignedOut = "User.SignedOut";
    public const string UserPasswordResetRequested = "User.PasswordResetRequested";
    public const string UserCredentialChanged = "User.CredentialChanged";
    public const string SessionRevoked = "Session.Revoked";
    public const string ShopSwitched = "Shop.Switched";
    public const string BillingDocumentDownloaded = "BillingDocument.Downloaded";
    public const string PaymentConfirmationDownloaded = "PaymentConfirmation.Downloaded";
}
