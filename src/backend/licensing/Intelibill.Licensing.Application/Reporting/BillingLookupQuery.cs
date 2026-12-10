using ErrorOr;
using Intelibill.Licensing.Application.AdminIdentities;
using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Payments;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Status;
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
            return await BillingLookupPages.ReadAsync(reader, cursors, clock, scope, input.Request, token);
        }, ct);

    public Task<ErrorOr<BillingLookupPageV1>> ProviderAsync(AdminSessionCaller caller, string kind, Guid? account,
        BillingLookupRequestV1? request, CancellationToken ct) => store.InReportingTransactionAsync<BillingLookupPageV1>(async token =>
    {
        var grant = await ReportingReadScope.AuthorizeAccessAttentionAsync(store, sessionClock, caller, token);
        if (grant.IsError)
            return grant.Errors;
        if (request is null)
            return ReportingErrors.InvalidPage;
        var allowed = BillingLookupPages.Required(request.Purpose);
        if ((allowed & grant.Value.Capabilities) == 0)
            return ReportingErrors.Denied;
        var scope = new BillingLookupScope(kind, request.Purpose!, account, caller.AdminId, caller.SessionId, true, (int)grant.Value.Capabilities);
        var page = await BillingLookupPages.ReadAsync(reader, cursors, clock, scope, request, token);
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
        if ((BillingLookupPages.Required(request.Purpose) & grant.Value.Capabilities) == 0)
            return ReportingErrors.Denied;
        if (request.Targets is not { Length: <= 100 } targets ||
            targets.Any(row => row is null || row.AccountId == Guid.Empty || row.OrderId == Guid.Empty))
            return ReportingErrors.InvalidPage;
        var items = await reader.DescriptorsAsync(caller, request, clock.Time.GetUtcNow(), token);
        return sessionClock.GetUtcNow() < grant.Value.Deadline ? new BillingDescriptorPage(items) : AdminRefreshErrors.SessionEnded;
    }, ct);
}

public sealed record BillingLookupClock(TimeProvider Time);
