using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Reporting;

public sealed record BillingDescriptorTarget(Guid AccountId, Guid? OrderId);
public sealed record BillingDescriptorRequest(string Purpose, BillingDescriptorTarget[] Targets);
public sealed record BillingDescriptor(Guid AccountId, string AccountName, string AccountReference, Guid? OrderId,
    string? OrderName, string? OrderReference);
public sealed record BillingDescriptorPage(List<BillingDescriptor> Items);

public interface IBillingLookupReader
{
    Task<long> FinanceRevisionAsync(AdminSessionCaller caller, CancellationToken ct);
    Task<List<BillingDescriptor>> DescriptorsAsync(AdminSessionCaller caller, BillingDescriptorRequest request, DateTimeOffset at,
        CancellationToken ct);
    Task<List<BillingLookupItemV1>> PageAsync(
        BillingLookupScope scope, BillingLookupRequestV1 request, ReportingCursor? after, DateTimeOffset at, CancellationToken ct);
}

public sealed record BillingLookupScope(string Kind, string Purpose, Guid? Account, Guid Actor, Guid Session, bool Provider, int LiveRole);

public sealed class BillingLookupQuery(ISubscriptionStatusStore store, IBillingDelegationAccess delegation, IBillingLookupReader reader,
    IReportingCursorProtector cursors, TimeProvider sessionClock, BillingLookupClock clock, IBillingAccountStore accounts)
{
    public Task<ErrorOr<long>> FinanceRevisionAsync(AdminSessionCaller caller, CancellationToken ct) =>
        store.InReportingTransactionAsync<long>(async token =>
        {
            var grant = await ReportingReadScope.AuthorizeUntilAsync(store, sessionClock, caller, token);
            if (grant.IsError)
                return grant.Errors;
            if (!grant.Value.Partitions.Contains(ReportingPartitions.Finance))
                return MoneyReportErrors.FinanceDenied;
            var revision = await reader.FinanceRevisionAsync(caller, token);
            return sessionClock.GetUtcNow() < grant.Value.Deadline ? revision : AdminRefreshErrors.SessionEnded;
        }, ct);

    public Task<ErrorOr<BillingLookupPageV1>> MerchantAsync(VerifiedBillingDelegation proof, MerchantOrderLookupV1 input,
        CancellationToken ct) => delegation.ExecuteAsync<BillingLookupPageV1>(proof, async (_, token) =>
        {
            if (input.SessionId == Guid.Empty || input.Request is not { Purpose: null or "history" } ||
                proof.AccountId is not { } account)
                return CheckoutOrderErrors.Invalid;
            var membership = await accounts.FindAsync(account, proof.ActorId, token);
            if (membership is null) return CheckoutOrderErrors.Missing;
            var scope = new BillingLookupScope("orders", "history", account, proof.ActorId, input.SessionId, false, (int)membership.Role);
            return await PageAsync(scope, input.Request, token);
        }, ct);

    public Task<ErrorOr<BillingLookupPageV1>> ProviderAsync(AdminSessionCaller caller, string kind, Guid? account,
        BillingLookupRequestV1? request, CancellationToken ct) => store.InReportingTransactionAsync<BillingLookupPageV1>(async token =>
    {
        var grant = await ReportingReadScope.AuthorizeAccessAttentionAsync(store, sessionClock, caller, token);
        if (grant.IsError)
            return grant.Errors;
        if (request is null)
            return ReportingErrors.InvalidPage;
        var allowed = Required(request.Purpose);
        if ((allowed & grant.Value.Capabilities) == 0)
            return ReportingErrors.Denied;
        var scope = new BillingLookupScope(kind, request.Purpose!, account, caller.AdminId, caller.SessionId, true, (int)grant.Value.Capabilities);
        var page = await PageAsync(scope, request, token);
        return sessionClock.GetUtcNow() < grant.Value.Deadline ? page : AdminRefreshErrors.SessionEnded;
    }, ct);

    public Task<ErrorOr<BillingDescriptorPage>> DescriptorsAsync(AdminSessionCaller caller, BillingDescriptorRequest? request,
        CancellationToken ct) => store.InReportingTransactionAsync<BillingDescriptorPage>(async token =>
    {
        var grant = await ReportingReadScope.AuthorizeAccessAttentionAsync(store, sessionClock, caller, token);
        if (grant.IsError)
            return grant.Errors;
        if (request is null)
            return ReportingErrors.InvalidPage;
        if ((Required(request.Purpose) & grant.Value.Capabilities) == 0)
            return ReportingErrors.Denied;
        if (request.Targets is not { Length: <= 100 } targets ||
            targets.Any(row => row is null || row.AccountId == Guid.Empty || row.OrderId == Guid.Empty))
            return ReportingErrors.InvalidPage;
        var items = await reader.DescriptorsAsync(caller, request, clock.Time.GetUtcNow(), token);
        return sessionClock.GetUtcNow() < grant.Value.Deadline ? new BillingDescriptorPage(items) : AdminRefreshErrors.SessionEnded;
    }, ct);

    private async Task<ErrorOr<BillingLookupPageV1>> PageAsync(BillingLookupScope scope, BillingLookupRequestV1 request,
        CancellationToken ct)
    {
        if (!request.IsValid())
            return scope.Provider ? ReportingErrors.InvalidPage : CheckoutOrderErrors.Invalid;
        request = request with { Query = request.Query?.Trim() ?? "", Purpose = scope.Purpose };
        var kind = "billing-lookup-" + scope.Kind;
        var account = scope.Account ?? Guid.Empty;
        var fingerprint = CheckoutOrdersV1.Digest(scope, request with { After = null });
        var decoded = ReportingCursor.Decode(cursors, request.After, kind, account, null);
        if (decoded.IsError || decoded.Value is { } prior && prior.Fingerprint != fingerprint)
            return scope.Provider ? ReportingErrors.InvalidPage : CheckoutOrderErrors.Invalid;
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

    private static AdminCapability Required(string? purpose) => purpose switch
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

public sealed record BillingLookupClock(TimeProvider Time);
