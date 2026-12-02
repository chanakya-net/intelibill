namespace Intelibill.Shared.Contracts.V1;

/// <summary>
/// Licensing tells a connected merchant replica that billing data changed for these scopes, or for
/// <see cref="Everything"/> when it cannot name them. It carries no billing data and grants nothing: the merchant
/// answers with its ordinary signed, authorised change-stamp read.
/// </summary>
public sealed record BillingChangeHintV1(Guid[] Accounts, Guid[] Actors, bool Catalogue, bool Everything = false)
{
    public const string Path = "/internal/licensing/v1/billing-change-hints";
    public const string Method = "BillingChanged";

    /// <summary>The PostgreSQL notification channel every Licensing replica listens on.</summary>
    public const string Channel = "billing_change_hints";

    public static BillingChangeHintV1 All { get; } = new([], [], Catalogue: false, Everything: true);
}
