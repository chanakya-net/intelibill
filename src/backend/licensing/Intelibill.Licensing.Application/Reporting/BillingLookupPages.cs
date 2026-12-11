using ErrorOr;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

/// <summary>
/// What every billing lookup shares: one page and its sealed cursor, for the provider and the merchant, and the
/// capabilities a provider purpose needs.
/// </summary>
internal static class BillingLookupPages
{
    internal static async Task<ErrorOr<BillingLookupPageV1>> ReadAsync(
        IBillingLookupReader reader,
        IReportingCursorProtector cursors,
        BillingLookupClock clock,
        BillingLookupScope scope,
        BillingLookupRequestV1 request,
        CancellationToken ct)
    {
        if (!request.IsValid())
        {
            return scope.Provider ? Errors.Reporting.InvalidPage : Errors.Billing.CheckoutInvalid;
        }

        request = request with { Query = request.Query?.Trim() ?? "", Purpose = scope.Purpose };
        var kind = "billing-lookup-" + scope.Kind;
        var account = scope.Account ?? Guid.Empty;
        var fingerprint = CheckoutOrdersV1.Digest(scope, request with { After = null });
        var decoded = ReportingCursor.Decode(cursors, request.After, kind, account, null);
        if (decoded.IsError || decoded.Value is { } prior && prior.Fingerprint != fingerprint)
        {
            return scope.Provider ? Errors.Reporting.InvalidPage : Errors.Billing.CheckoutInvalid;
        }

        var at = clock.Time.GetUtcNow();
        var rows = await reader.PageAsync(scope, request, decoded.Value, at, ct);
        var items = rows.Take(BillingLookupsV1.PageSize).ToArray();
        var last = items.LastOrDefault();
        var next = rows.Count > items.Length && last is not null
            ? new ReportingCursor(1, kind, account, null, [], fingerprint, last.Id, LastAt: last.CreatedAt, LastKey: last.Name)
                .Encode(cursors)
            : null;
        return new BillingLookupPageV1(scope.Account, items, next);
    }

    internal static AdminCapability Required(string? purpose) => purpose switch
    {
        "manual-payment" or "documents" or "refund" or "finance-attention" or "money-report" => AdminCapability.Billing,
        "trial-extension" or "complimentary-grant" or "reopening" or "coverage-review" or "service-restoration"
            => AdminCapability.LicensingManager,
        "suspension" => AdminCapability.SecurityAdministrator | AdminCapability.Support,
        "account-status" => AdminCapability.Billing | AdminCapability.Support | AdminCapability.LicensingManager,
        "device-permits" => AdminCapability.SecurityAdministrator | AdminCapability.Support | AdminCapability.LicensingManager,
        "timeline" or "access-attention" => AdminCapability.Billing | AdminCapability.Support |
            AdminCapability.LicensingManager | AdminCapability.SecurityAdministrator,
        _ => AdminCapability.None,
    };
}
