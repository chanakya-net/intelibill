namespace Intelibill.Shared.Contracts.V1;

public sealed record BillingChangeStampsV1(string Catalogue, string? Account, string? Memberships = null)
{
    public const int LifetimeSeconds = 5;
    public static bool IsObservation(string action) => action is CatalogueAction or AccountAction;

    public const string Root = MerchantBillingDelegationV1.InternalPrefix + "/change-stamps";
    public const string CatalogueAction = "billing.changes.catalogue";
    public const string AccountAction = "billing.changes.account";
    public static string Path(Guid? account) => account is { } id ? $"{Root}/{id:D}" : Root;
    public static string Action(Guid? account) => account is null ? CatalogueAction : AccountAction;
}
