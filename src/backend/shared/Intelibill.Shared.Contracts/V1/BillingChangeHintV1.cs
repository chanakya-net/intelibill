namespace Intelibill.Shared.Contracts.V1;

/// <summary>
/// Licensing tells a connected merchant replica that billing data changed for these scopes. It carries no billing
/// data and grants nothing: the merchant answers with its ordinary signed, authorised change-stamp read.
/// </summary>
public sealed record BillingChangeHintV1(Guid[] Accounts, Guid[] Actors, bool Catalogue)
{
    public const string Path = "/internal/licensing/v1/billing-change-hints";
    public const string Method = "BillingChanged";
}
