using Intelibill.Infrastructure.Data.Records;
using Intelibill.Shared.Web.Persistence;
using System.Data;
using ErrorOr;
using Intelibill.Application.Common.Licensing;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Policies;
using Intelibill.Infrastructure.Data;
using Intelibill.Infrastructure.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;
using LicenceErrors = Intelibill.Application.Common.Errors.Errors.Licence;

namespace Intelibill.Infrastructure.Licensing;

public sealed class ShopLicenceFence(
    ApplicationDbContext db,
    ILicenceActionPolicy policy,
    TimeProvider clock,
    IOptionsMonitor<LicensingEnforcementOptions>? enforcementOptions = null)
    : IShopLicenceFence
{
    private const string Savepoint = "shop_licence_fence";

    public Task<ErrorOr<ShopLicenceLease>> EnterAsync(Guid shopId, LicenceAction action, CancellationToken cancellationToken)
    {
        // The second binding read must see a projection that committed while we waited for the lock.
        if (Transaction.GetDbTransaction().IsolationLevel != IsolationLevel.ReadCommitted)
        {
            throw new InvalidOperationException("The shop licence fence requires a read-committed source transaction.");
        }

        return WithinBudgetAsync(() => ReadUnderFenceAsync(shopId, action, cancellationToken), cancellationToken);
    }

    internal Task<ErrorOr<Success>> EnterProjectionAsync(Guid accountId, Guid shopId, CancellationToken ct) =>
        WithinBudgetAsync<Success>(async () =>
        {
            await LockAsync(accountId, shopId, shared: false, ct);
            return Result.Success;
        }, ct);

    internal Task<ErrorOr<Success>> EnterDualProjectionAsync(Guid accountId, Guid firstShopId, Guid secondShopId, CancellationToken ct) =>
        WithinBudgetAsync<Success>(async () =>
        {
            foreach (var shopId in new[] { firstShopId, secondShopId }.Distinct().Order())
            {
                await LockAsync(accountId, shopId, shared: false, ct);
            }

            return Result.Success;
        }, ct);

    internal Task<ErrorOr<Success>> EnterObservationAsync(Guid accountId, Guid[] shopIds, CancellationToken ct) =>
        WithinBudgetAsync<Success>(async () =>
        {
            foreach (var shopId in shopIds.Order())
            {
                await LockAsync(accountId, shopId, shared: true, ct);
            }

            return Result.Success;
        }, ct);

    private async Task<ErrorOr<ShopLicenceLease>> ReadUnderFenceAsync(Guid shopId, LicenceAction action, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var scope = await db.Database.SqlQuery<Guid?>(
            $"SELECT nullif(current_setting('app.active_shop_id', true), '')::uuid AS \"Value\"").SingleAsync(ct);
        if (scope != shopId)
        {
            return LicenceErrors.ScopeMismatch;
        }

        // Discover the account before taking either lock. An initial projection can appear between
        // this read and the shop lock. Retry if the binding changed, so we never lock shop then account.
        var shops = db.Set<ShopLicenseState>().AsNoTracking().Where(row => row.ShopId == shopId);
        var accountId = await shops.Select(row => (Guid?)row.AccountId).SingleOrDefaultAsync(ct);
        await LockAsync(accountId, shopId, shared: true, ct);

        var shop = await shops.SingleOrDefaultAsync(ct);
        if (shop?.AccountId != accountId)
        {
            return LicenceErrors.Busy;
        }

        if (shop is { Basis: "Paid", TermId: { } paidTerm })
        {
            await ApplyExceptionCutoffAsync(shop, paidTerm, ct);
        }

        var account = accountId is { } id
            ? await db.Set<AccountLicenseRestriction>().AsNoTracking().SingleOrDefaultAsync(row => row.AccountId == id, ct)
            : null;
        var proofs = shop is null ? null : await ReadProofIssuanceAsync(shopId, ct);
        // A sibling can advance the shared account head; the shop's own slot activation still gates its trading.
        var pending = await CoverageActivationEvidence.IsPendingAsync(db, shop, ct);
        var now = clock.GetUtcNow();
        var enforcementEnabled = enforcementOptions?.CurrentValue.EnforcementEnabled == true;
        return new ShopLicenceLease(shopId, accountId, account?.Revision, shop?.Revision,
            policy.Decide(action, shop, account, proofs, now, pending, enforcementEnabled))
        {
            Reevaluate = () => policy.Decide(
                action,
                shop,
                account,
                proofs,
                clock.GetUtcNow(),
                pending,
                enforcementOptions?.CurrentValue.EnforcementEnabled == true),
            EffectiveSuspension = LicenseProjectionPolicy.EffectiveSuspension(shop, account, now),
            ReleasedAccountRestriction = account?.ReleasedRevision ?? account?.PreviousReleaseRevision,
            ReleasedShopRestriction = Math.Max(shop?.ReleasedRevision ?? 0, shop?.ReopenedRevision ?? 0),
            UndatedTradingRestriction = HasUndatedTradingRestriction(shop, account),
            MemberAllowance = await ReadMemberAllowanceAsync(shop, action, enforcementEnabled, now, ct),
            AffiliationRequestId = shop?.AffiliationRequestId,
            AccountEvidenceId = account?.EvidenceId,
            ShopEvidenceId = shop?.EvidenceId,
        };
    }

    private static bool HasUndatedTradingRestriction(ShopLicenseState? shop, AccountLicenseRestriction? account) =>
        shop?.State == "Closed" ||
            (shop?.State == "Suspended" && shop.SuspensionEffectiveAt is null) ||
            (account?.Restriction == "Trading" && account.SuspensionEffectiveAt is null);

    private async Task<int?> ReadMemberAllowanceAsync(
        ShopLicenseState? shop,
        LicenceAction action,
        bool enforcementEnabled,
        DateTimeOffset now,
        CancellationToken ct) =>
        shop is { TermId: { } term }
            && (shop.EnforcementActivatedAt is not null || enforcementEnabled)
            && action == LicenceAction.OperationalCapacity
            ? await AppliedAllowanceAsync(shop, term, now, ct) ?? shop.MemberAllowance
            : shop?.MemberAllowance;

    private async Task ApplyExceptionCutoffAsync(ShopLicenseState shop, Guid termId, CancellationToken ct)
    {
        // Raw SQL reason: Pending EF conversion: preserve this legacy query's snapshot, null and authorization semantics until converted.
        var cutoff = await db.Database.SqlQuery<DateTimeOffset?>($"""
            SELECT least(public.transfer_source_cutoff({shop.ShopId},{shop.AffiliationRequestId}),min(cutoff_at)) AS "Value"
            FROM public.merchant_coverage_exception_cutoffs
            WHERE shop_id = {shop.ShopId} AND account_id = {shop.AccountId}
                AND affiliation_request_id = {shop.AffiliationRequestId} AND term_id = {termId}
            """).SingleAsync(ct);
        if (cutoff is not { } end)
        {
            return;
        }

        var nextEnd = shop.AccessEndsAt is { } current && current < end ? current : end;
        var nextBoundary = shop.NextBoundary is { } bound && bound < end ? bound : end;
        shop.Apply(shop.Revision, shop.UpstreamVerifiedAt, shop.State, shop.TermId, shop.Basis, shop.StartsAt,
            nextEnd, nextBoundary, shop.ShopCapacity, shop.MemberAllowance, shop.EvidenceId, shop.SuspensionMode,
            shop.SuspensionEffectiveAt, shop.SuspensionExplanation, shop.ReleasedRevision, shop.ReopenedRevision, shop.ClosureRevision);
    }

    private async Task<int?> AppliedAllowanceAsync(ShopLicenseState shop, Guid term, DateTimeOffset now, CancellationToken ct)
    {
        var reduced = await db.Set<AppliedShopReductionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (((((persistedRow.ShopId == shop.ShopId
                && persistedRow.AccountId == shop.AccountId)
                && persistedRow.PredecessorTermId == term)
                && persistedRow.AffiliationId == shop.AffiliationRequestId)
                && persistedRow.StartsAt <= now)
                && persistedRow.PaidThrough > now))
            .OrderByDescending(persistedRow => persistedRow.Generation)
            .Take(1)
            .Select(persistedRow => (int?)persistedRow.Members)
            .SingleOrDefaultAsync(ct);
        if (reduced is not null)
        {
            return reduced;
        }

        var increased = await db.Set<AppliedShopCapacityRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((((persistedRow.ShopId == shop.ShopId
                && persistedRow.AccountId == shop.AccountId)
                && persistedRow.TermId == term)
                && persistedRow.AffiliationId == shop.AffiliationRequestId)
                && persistedRow.PaidThrough > now))
            .OrderByDescending(persistedRow => persistedRow.Revision)
            .Take(1)
            .Select(persistedRow => (int?)persistedRow.Members)
            .SingleOrDefaultAsync(ct);
        if (increased is not null)
        {
            return increased;
        }

        return await db.Set<AppliedShopReductionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => (((((persistedRow.ShopId == shop.ShopId
                && persistedRow.AccountId == shop.AccountId)
                && persistedRow.SuccessorTermId == term)
                && persistedRow.AffiliationId == shop.AffiliationRequestId)
                && persistedRow.StartsAt <= now)
                && persistedRow.PaidThrough > now))
            .OrderByDescending(persistedRow => persistedRow.Generation)
            .Take(1)
            .Select(persistedRow => (int?)persistedRow.Members)
            .SingleOrDefaultAsync(ct);
    }

    // The account head may rest on a sibling shop's evidence, which row security rightly hides from this shop.
    internal async Task<LicenseProofIssuance?> ReadProofIssuanceAsync(
        Guid shopId,
        CancellationToken ct) =>
        (await db.MerchantLicenceProofIssuance(shopId)
        .AsNoTracking()
        .Select(
            persistedRow => new LicenseProofIssuance(
            (DateTimeOffset?)persistedRow.ShopIssuedAt,
            (DateTimeOffset?)persistedRow.AccountIssuedAt))
        .ToListAsync(ct)).SingleOrDefault();

    private async Task<ErrorOr<T>> WithinBudgetAsync<T>(Func<Task<ErrorOr<T>>> acquire, CancellationToken ct)
    {
        var transaction = Transaction;
        await transaction.CreateSavepointAsync(Savepoint, ct);
        ErrorOr<T> result;
        try
        {
            var previous = await db.ReadLockTimeoutAsync(ct);
            await SetTimeoutAsync(DatabaseLockTimeouts.Value(db, LockWait.Brief), ct);
            result = await acquire();
            if (!result.IsError)
            {
                await SetTimeoutAsync(previous, ct);
            }
        }
        catch (Exception error) when (error.GetBaseException() is PostgresException { SqlState: PostgresErrorCodes.LockNotAvailable })
        {
            result = LicenceErrors.Busy;
        }
        catch
        {
            await UndoAsync(transaction);
            throw;
        }

        // PostgreSQL aborts a transaction on a lock timeout. Rollback also restores lock_timeout
        // and releases any partial locks; successful locks survive savepoint release until commit.
        if (result.IsError)
        {
            await UndoAsync(transaction);
        }
        else
        {
            await transaction.ReleaseSavepointAsync(Savepoint, CancellationToken.None);
        }

        return result;
    }

    private IDbContextTransaction Transaction => db.Database.CurrentTransaction
        ?? throw new InvalidOperationException("The shop licence fence requires an open transaction.");

    private Task<bool> LockAsync(
        Guid? accountId,
        Guid shopId,
        bool shared,
        CancellationToken ct) => db.TakeMerchantLicenceFence(accountId, shopId, shared)
        .SingleAsync(ct);

    private Task<int> SetTimeoutAsync(string timeout, CancellationToken ct) =>
        db.SetLocalConfigAsync("lock_timeout", timeout, ct);

    private static async Task UndoAsync(IDbContextTransaction transaction)
    {
        await transaction.RollbackToSavepointAsync(Savepoint, CancellationToken.None);
        await transaction.ReleaseSavepointAsync(Savepoint, CancellationToken.None);
    }
}
