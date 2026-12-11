using System.Globalization;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Gst;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Periods.DTOs;
using Intelibill.Application.Features.Shops.GstFilingProfile;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using AppErrors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Periods.Services;

/// <summary>
/// Executes prepare and file transitions on a <see cref="GstReturnPeriod"/> inside
/// <see cref="IFinancialOperationExecutor"/> under the fixed lock order:
/// posting months ascending (FOR SHARE for prepare, FOR UPDATE for file) → GST return period row (FOR UPDATE).
/// </summary>
public sealed class GstReturnTransitionRunner(
    IShopRepository shopRepository,
    IGstFilingProfileReader filingProfileReader,
    IPostingPeriodRepository postingPeriodRepository,
    IGstReturnPeriodRepository gstReturnPeriodRepository,
    IEnumerable<IGstReturnFiguresSource> figuresSources,
    IFinancialOperationExecutor operationExecutor,
    IUnitOfWork unitOfWork,
    IBusinessClock businessClock,
    ILiveSessionAuthority authority)
{
    private sealed record PreparePayload(
        string Action,
        GstReturnType ReturnType,
        DateOnly PeriodStart,
        string ExpectedHash);

    private sealed record FilePayload(
        string Action,
        GstReturnType ReturnType,
        DateOnly PeriodStart,
        string ExpectedHash,
        string Arn,
        DateOnly FiledOn);

    private sealed record ResolvedTarget(
        Shop Shop,
        GstReturnPeriodKey Key,
        IReadOnlyList<DateOnly> CoveredMonths,
        IGstReturnFiguresSource FiguresSource);

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<ErrorOr<GstReturnPeriodDetailDto>> PrepareAsync(
        Guid shopId,
        Guid actorUserId,
        GstReturnType returnType,
        DateOnly periodStart,
        string expectedHash,
        string operationKey,
        SessionClaims? session,
        CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        if (await AuthorizeOwnerAsync(shopId, actorUserId, session, cancellationToken) is { } denial)
        {
            return denial;
        }

        var target = await ResolveTargetAsync(shopId, returnType, periodStart, cancellationToken);
        if (target.IsError)
        {
            return target.Errors;
        }

        var key = FinancialOperationHasher.NormalizeKey(operationKey)
            ?? throw new InvalidOperationException("The validator requires an operation key.");
        var normalizedHash = GstArn.NormalizeHash(expectedHash)!;
        var requestHash = FinancialOperationHasher.Compute(
            new PreparePayload(
                nameof(FinancialOperationType.GstReturnPrepare),
                returnType,
                periodStart,
                normalizedHash));

        return await operationExecutor.ExecuteAsync(
            BuildScope(shopId, FinancialOperationType.GstReturnPrepare, key, actorUserId, session),
            actorUserId,
            shopId,
            requestHash,
            ct => ExecutePrepareAsync(target.Value, actorUserId, normalizedHash, session, ct),
            cancellationToken);
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public async Task<ErrorOr<GstReturnPeriodDetailDto>> FileAsync(
        Guid shopId,
        Guid actorUserId,
        GstReturnType returnType,
        DateOnly periodStart,
        string expectedHash,
        string arn,
        DateOnly filedOn,
        string operationKey,
        SessionClaims? session,
        CancellationToken cancellationToken)
#pragma warning restore IB1004
    {
        if (await AuthorizeOwnerAsync(shopId, actorUserId, session, cancellationToken) is { } denial)
        {
            return denial;
        }

        var target = await ResolveTargetAsync(shopId, returnType, periodStart, cancellationToken);
        if (target.IsError)
        {
            return target.Errors;
        }

        var key = FinancialOperationHasher.NormalizeKey(operationKey)
            ?? throw new InvalidOperationException("The validator requires an operation key.");
        var normalizedHash = GstArn.NormalizeHash(expectedHash)!;
        var normalizedArn = GstArn.Normalize(arn)!;
        var requestHash = FinancialOperationHasher.Compute(
            new FilePayload(
                nameof(FinancialOperationType.GstReturnFile),
                returnType,
                periodStart,
                normalizedHash,
                normalizedArn,
                filedOn));

        return await operationExecutor.ExecuteAsync(
            BuildScope(shopId, FinancialOperationType.GstReturnFile, key, actorUserId, session),
            actorUserId,
            shopId,
            requestHash,
            ct => ExecuteFileAsync(target.Value, actorUserId, new FilingEvidence(normalizedHash, normalizedArn, filedOn), session, ct),
            cancellationToken);
    }

    private async Task<ErrorOr<GstReturnPeriodDetailDto>> ExecutePrepareAsync(
        ResolvedTarget target,
        Guid actorUserId,
        string expectedHash,
        SessionClaims? session,
        CancellationToken ct)
    {
        // Lock order: 1) covered posting months ascending (FOR SHARE) -> 2) GST return period row (FOR UPDATE).
        // Prepare uses FOR SHARE on posting months so it gets a consistent read without blocking concurrent sales.
        foreach (var monthStart in target.CoveredMonths)
        {
            var shareOutcome = await postingPeriodRepository.LockForShareAsync(target.Shop.Id, monthStart, ct);
            if (shareOutcome == RowLockOutcome.TimedOut)
            {
                return AppErrors.PostingPeriod.Busy;
            }
        }

        var lockedGst = await gstReturnPeriodRepository.LockForTransitionAsync(target.Key, ct);
        if (lockedGst.Outcome == RowLockOutcome.TimedOut)
        {
            return AppErrors.GstReturn.Busy;
        }

        var period = lockedGst.Period
            ?? throw new InvalidOperationException("The GST return period row was not visible after it was ensured.");

        if (await AuthorizeOwnerAsync(target.Shop.Id, actorUserId, session, ct) is { } denial)
        {
            return denial;
        }

        var now = businessClock.UtcNow;
        var today = businessClock.Today(target.Shop.BusinessTimeZoneId);
        var figures = await target.FiguresSource.ComputeAsync(target.Key, ct);
        if (figures.IsError)
        {
            return figures.Errors;
        }

        var prepared = period.Prepare(figures.Value, actorUserId, now, today, expectedHash);
        if (prepared.IsError)
        {
            return prepared.Errors;
        }

        await gstReturnPeriodRepository.AddEventAsync(prepared.Value, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return await LoadDetailAsync(period, ct);
    }

    private readonly record struct FilingEvidence(
        string ExpectedHash,
        string Arn,
        DateOnly FiledOn);

    private async Task<ErrorOr<GstReturnPeriodDetailDto>> ExecuteFileAsync(
        ResolvedTarget target,
        Guid actorUserId,
        FilingEvidence filingEvidence,
        SessionClaims? session,
        CancellationToken ct)
    {
        var (expectedHash, arn, filedOn) = filingEvidence;

        // Lock order: 1) covered posting months ascending (FOR UPDATE) -> 2) GST return period row (FOR UPDATE).
        // Locking posting months FOR UPDATE first waits for every in-flight posting in those months to commit
        // (they hold FOR SHARE) and ensures later postings see the closed/filed state without deadlock.
        var lockedPostingPeriods = new List<PostingPeriod>(target.CoveredMonths.Count);
        foreach (var monthStart in target.CoveredMonths)
        {
            var lockedMonth = await postingPeriodRepository.LockForTransitionAsync(target.Shop.Id, monthStart, ct);
            if (lockedMonth.Outcome == RowLockOutcome.TimedOut)
            {
                return AppErrors.PostingPeriod.Busy;
            }

            var postingPeriod = lockedMonth.Period
                ?? throw new InvalidOperationException("The posting period row was not visible after it was ensured.");
            lockedPostingPeriods.Add(postingPeriod);
        }

        var lockedGst = await gstReturnPeriodRepository.LockForTransitionAsync(target.Key, ct);
        if (lockedGst.Outcome == RowLockOutcome.TimedOut)
        {
            return AppErrors.GstReturn.Busy;
        }

        var period = lockedGst.Period
            ?? throw new InvalidOperationException("The GST return period row was not visible after it was ensured.");

        if (await AuthorizeOwnerAsync(target.Shop.Id, actorUserId, session, ct) is { } denial)
        {
            return denial;
        }

        var now = businessClock.UtcNow;
        var today = businessClock.Today(target.Shop.BusinessTimeZoneId);
        var figures = await target.FiguresSource.ComputeAsync(target.Key, ct);
        if (figures.IsError)
        {
            return figures.Errors;
        }

        var filed = period.File(figures.Value, expectedHash, arn, filedOn, actorUserId, now, today);
        if (filed.IsError)
        {
            return filed.Errors;
        }

        if (target.Key.ReturnType is GstReturnType.Gstr1 or GstReturnType.Gstr3b)
        {
            var closeResult = await CloseOpenPostingMonthsAsync(
                lockedPostingPeriods,
                target.Key,
                period.Arn!,
                actorUserId,
                (now, today),
                ct);
            if (closeResult.IsError)
            {
                return closeResult.Errors;
            }
        }

        await gstReturnPeriodRepository.AddEventAsync(filed.Value, ct);
        await unitOfWork.SaveChangesAsync(ct);

        return await LoadDetailAsync(period, ct);
    }

    private async Task<ErrorOr<Success>> CloseOpenPostingMonthsAsync(
        List<PostingPeriod> lockedPostingPeriods,
        GstReturnPeriodKey key,
        string arn,
        Guid actorUserId,
        (DateTimeOffset Now, DateOnly Today) posting,
        CancellationToken ct)
    {
        var (now, today) = posting;

        var label = FormatReturnTypeLabel(key.ReturnType);
        var periodCode = key.PeriodStart.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var reason = $"GST return {label} {periodCode} filed, ARN {arn}";

        foreach (var postingPeriod in lockedPostingPeriods)
        {
            if (postingPeriod.State == PostingPeriodState.Closed)
            {
                continue;
            }

            var closed = postingPeriod.Close(actorUserId, now, today, reason);
            if (closed.IsError)
            {
                return closed.Errors;
            }

            await postingPeriodRepository.AddEventAsync(closed.Value, ct);
        }

        return Result.Success;
    }

    private async Task<ErrorOr<ResolvedTarget>> ResolveTargetAsync(
        Guid shopId,
        GstReturnType returnType,
        DateOnly periodStart,
        CancellationToken ct)
    {
        var shop = await shopRepository.GetByIdAsync(shopId, ct);
        if (shop is null)
        {
            return AppErrors.Shop.ShopNotFound;
        }

        var gstin = shop.TaxRegime == TaxRegime.Regular ? Gstin.Normalize(shop.GstNumber) : null;
        if (gstin is null || !Gstin.IsValid(gstin))
        {
            return AppErrors.GstReturn.NotApplicable;
        }

        var profile = await filingProfileReader.InForceOnAsync(shopId, periodStart, ct);
        var frequency = profile?.FilingFrequency ?? GstFilingFrequency.Monthly;
        if (!GstReturnPeriodRules.IsApplicable(returnType, frequency, periodStart))
        {
            return AppErrors.GstReturn.NotApplicable;
        }

        var source = figuresSources.FirstOrDefault(s => s.Type == returnType);
        if (source is null)
        {
            return AppErrors.GstReturn.FiguresUnavailable;
        }

        var kind = GstReturnPeriodRules.PeriodKindFor(returnType, frequency);
        var periodEnd = GstReturnPeriodRules.PeriodEndOf(kind, periodStart);
        var key = new GstReturnPeriodKey(shopId, gstin, returnType, kind, periodStart, periodEnd);
        var coveredMonths = GstReturnPeriodRules.CoveredMonths(kind, periodStart);

        return new ResolvedTarget(shop, key, coveredMonths, source);
    }

    private async Task<GstReturnPeriodDetailDto> LoadDetailAsync(
        GstReturnPeriod period,
        CancellationToken ct)
    {
        var events = await gstReturnPeriodRepository.GetEventsAsync(period.ShopId, [period.Id], ct);
        var spec = new GstReturnPeriodRules.ReturnPeriodSpec(
            period.ReturnType,
            period.PeriodKind,
            period.PeriodStart,
            period.PeriodEnd);
        var carriedForward = await GstReturnPeriodMapper.LoadCarriedForwardCountAsync(
            gstReturnPeriodRepository,
            period.ShopId,
            period.Gstin,
            spec,
            ct);
        return GstReturnPeriodMapper.MapDetail(period, events, carriedForward);
    }

    private FinancialOperationScope BuildScope(
        Guid shopId,
        FinancialOperationType operationType,
        string key,
        Guid actorUserId,
        SessionClaims? session) =>
        new(shopId, operationType, key)
        {
            SuspensionAction = LicenceAction.SourceCorrection,
            RecheckReplayAuthority = ct => AuthorizeOwnerAsync(shopId, actorUserId, session, ct),
            RecheckBeforeCommit = ct => AuthorizeOwnerAsync(shopId, actorUserId, session, ct),
        };

    private async Task<Error?> AuthorizeOwnerAsync(
        Guid shopId,
        Guid userId,
        SessionClaims? session,
        CancellationToken ct)
    {
        if (await authority.SessionDenialAsync(session, userId, shopId, ct) is { } denied)
        {
            return denied;
        }

        return await shopRepository.GetActiveRoleAsync(userId, shopId, ct) == ShopRole.Owner
            ? null
            : AppErrors.GstReturn.OwnerRequired;
    }

    private static string FormatReturnTypeLabel(GstReturnType type) =>
        type switch
        {
            GstReturnType.Gstr1 => "GSTR-1",
            GstReturnType.Iff => "IFF",
            GstReturnType.Gstr3b => "GSTR-3B",
            _ => type.ToString(),
        };
}
