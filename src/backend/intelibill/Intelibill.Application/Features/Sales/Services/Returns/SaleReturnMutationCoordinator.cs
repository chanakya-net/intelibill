using System.Data.Common;
using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.Sales.Services.Returns;

internal sealed class SaleReturnMutationCoordinator(
    ISaleRepository saleRepository,
    IShopRepository shopRepository,
    IPostingPeriodPolicy postingPeriodPolicy,
    IBusinessClock businessClock,
    IUnitOfWork unitOfWork, Intelibill.Application.Features.Expiry.IExpiryPolicyFence expiryFence,
    IShopLicenceFence licenceFence)
    : ISaleReturnMutationCoordinator
{
    public DateTimeOffset? PostingInstant { get; private set; }
    public GstReporting? GstReporting { get; private set; }

    // PostgreSQL SQLSTATEs that end the attempt without any effect and are safe to retry.
    private const string LockNotAvailable = "55P03";
    private const string DeadlockDetected = "40P01";
    private const string SerializationFailure = "40001";

    public Task<ErrorOr<TResult>> ExecuteAsync<TResult>(
        Guid shopId,
        Guid saleId,
        Func<CancellationToken, Task<ErrorOr<TResult>>> mutation,
        CancellationToken cancellationToken)
    {
        return ExecuteAsync(
            shopId,
            _ => Task.FromResult<ErrorOr<SaleReturnLockTarget>>(new SaleReturnLockTarget(saleId, [])),
            _ => Task.FromResult<ErrorOr<Success>>(Result.Success),
            (_, ct) => mutation(ct),
            true,
            cancellationToken);
    }

    public async Task<ErrorOr<TResult>> ExecuteAsync<TResult>(Guid shopId,
        Func<CancellationToken, Task<ErrorOr<SaleReturnLockTarget>>> resolveSale,
        Func<CancellationToken, Task<ErrorOr<Success>>> beforeBusinessLocks,
        Func<ShopLicenceLease, CancellationToken, Task<ErrorOr<TResult>>> mutation,
        bool ownsTransaction, CancellationToken cancellationToken)
    {
        if (ownsTransaction)
        {
            await unitOfWork.BeginTransactionAsync(cancellationToken);
        }

        var committed = false;
        var failing = false;
        try
        {
            var result = await ExecuteUnderFenceAsync(shopId, resolveSale, beforeBusinessLocks, mutation, cancellationToken);
            if (result.IsError)
            {
                return result;
            }

            if (ownsTransaction)
            {
                await unitOfWork.CommitTransactionAsync(cancellationToken);
            }

            committed = true;
            return result;
        }
        catch (Exception ex) when (unitOfWork.IsConcurrencyConflict(ex))
        {
            // A batch or aggregate the mutation changed was written by a sale or stock correction
            // that does not take the sale lock. Nothing was kept; the caller can reload and retry.
            return Errors.Sale.ReturnConcurrentChange;
        }
        catch (Exception ex) when (SqlStateOf(ex) == LockNotAvailable)
        {
            // A later lock (credit note, batch row at save) was held past the transaction's budget.
            return Errors.Sale.ReturnSaleBusy;
        }
        catch (Exception ex) when (SqlStateOf(ex) is DeadlockDetected or SerializationFailure)
        {
            return Errors.Sale.ReturnConcurrentChange;
        }
        catch (Exception) when (MarkFailing(ref failing))
        {
            throw; // Unreachable: the filter only records that an exception is on its way out.
        }
        finally
        {
            PostingInstant = null;
            GstReporting = null;
            if (ownsTransaction && !committed)
            {
                try
                {
                    // Not the request's token: an abandoned request must still give its locks back.
                    await unitOfWork.RollbackTransactionAsync(CancellationToken.None);
                }
#pragma warning disable CA1031 // Narrowing this catch would propagate previously handled failures.
                catch (Exception) when (failing)
#pragma warning restore CA1031
                {
                    // The exception already on its way out says what went wrong; a rollback that
                    // fails after it (broken connection) must not replace it.
                }

                unitOfWork.ClearChanges();
            }
        }
    }

    private async Task<ErrorOr<TResult>> ExecuteUnderFenceAsync<TResult>(Guid shopId,
        Func<CancellationToken, Task<ErrorOr<SaleReturnLockTarget>>> resolveSale,
        Func<CancellationToken, Task<ErrorOr<Success>>> beforeBusinessLocks,
        Func<ShopLicenceLease, CancellationToken, Task<ErrorOr<TResult>>> mutation,
        CancellationToken ct)
    {
        var licence = await licenceFence.EnterAsync(shopId, LicenceAction.SourceCorrection, ct);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (SaleReturnSourcePolicy.Denial(licence.Value.CurrentDecision()) is { } denied)
        {
            return denied;
        }

        var target = await resolveSale(ct);
        if (target.IsError)
        {
            return target.Errors;
        }

        var periods = await LockReturnPeriodsAsync(shopId, target.Value, ct);
        if (periods.IsError)
        {
            return periods.Errors;
        }

        var expiry = await expiryFence.AcquireAsync(shopId, false, ct);
        if (expiry.IsError)
        {
            return expiry.Errors;
        }

        var ready = await beforeBusinessLocks(ct);
        if (ready.IsError)
        {
            return ready.Errors;
        }

        var outcome = await saleRepository.LockForReturnMutationAsync(shopId, target.Value.SaleId, ct);
        if (outcome != RowLockOutcome.Acquired)
        {
            return outcome switch
            {
                RowLockOutcome.NotFound => Errors.Sale.NotFound(target.Value.SaleId),
                RowLockOutcome.TimedOut => Errors.Sale.ReturnSaleBusy,
                _ => throw new InvalidOperationException($"Unknown sale lock outcome '{outcome}'."),
            };
        }

        if (SaleReturnSourcePolicy.Denial(licence.Value.CurrentDecision()) is { } lockDenial)
        {
            return lockDenial;
        }

        var result = await mutation(licence.Value, ct);
        return !result.IsError && SaleReturnSourcePolicy.Denial(licence.Value.CurrentDecision()) is { } writeDenial
            ? writeDenial : result;
    }

    private async Task<ErrorOr<Success>> LockReturnPeriodsAsync(
        Guid shopId,
        SaleReturnLockTarget target,
        CancellationToken ct)
    {
        var shop = await shopRepository.GetByIdAsync(shopId, ct);
        if (shop is null)
        {
            return Errors.Shop.ShopNotFound;
        }

        PostingInstant = businessClock.UtcNow;
        var today = businessClock.GetBusinessDate(PostingInstant.Value, shop.BusinessTimeZoneId);
        var periodError = await AuthorizePeriodsAsync(shopId, today, target.ExtraPostingDates, ct);
        if (target.CreditNoteVoidFence is { } gstVoidFence)
        {
            var isClosedCreditNotePeriod = periodError is { Count: > 0 }
                && (periodError[0].Code == Errors.GstCreditNote.OriginalPeriodClosedCode
                    || (periodError[0].Code == Errors.PostingPeriod.ClosedCode
                        && GstReturnMonth.Of(today).Value == gstVoidFence.ReturnPeriod));
            if (periodError is null || isClosedCreditNotePeriod)
            {
                var gstCancel = await postingPeriodPolicy.AuthorizeGstCancellationAsync(
                    shopId,
                    gstVoidFence.ReturnPeriod,
                    gstVoidFence.BuyerScope,
                    ct);
                if (gstCancel.IsError)
                {
                    return gstCancel.Errors;
                }
            }
        }

        if (periodError is { } closed)
        {
            return closed;
        }

        return Result.Success;
    }

    private async Task<List<Error>?> AuthorizePeriodsAsync(
        Guid shopId,
        DateOnly today,
        IReadOnlyList<DateOnly> extraPostingDates,
        CancellationToken ct)
    {
        if (extraPostingDates.Count == 0)
        {
            var single = await postingPeriodPolicy.AuthorizeForWriteAsync(shopId, today, ct);
            if (single.IsError)
            {
                return single.Errors;
            }

            GstReporting = single.Value?.Gst;
            return null;
        }

        var dates = new List<DateOnly>(1 + extraPostingDates.Count) { today };
        dates.AddRange(extraPostingDates);
        var multi = await postingPeriodPolicy.AuthorizeForWriteAsync(shopId, dates, ct);
        if (!multi.IsError)
        {
            var todayMonth = PostingPeriod.MonthOf(today).Start;
            GstReporting = multi.Value?.FirstOrDefault(lease => lease.StartDate == todayMonth)?.Gst;
            return null;
        }

        return MapClosedOriginalPeriodError(today, extraPostingDates, multi.Errors);
    }

    private static List<Error> MapClosedOriginalPeriodError(
        DateOnly today,
        IReadOnlyList<DateOnly> extraPostingDates,
        List<Error> errors)
    {
        if (errors.Count == 0 || errors[0].Code != Errors.PostingPeriod.ClosedCode)
        {
            return errors;
        }

        var todayMonth = PostingPeriod.MonthOf(today).Start;
        foreach (var extraDate in extraPostingDates)
        {
            var extraMonth = PostingPeriod.MonthOf(extraDate).Start;
            if (extraMonth == todayMonth)
            {
                continue;
            }

            if (string.Equals(
                errors[0].Description,
                Errors.PostingPeriod.Closed(extraMonth).Description,
                StringComparison.Ordinal))
            {
                return [Errors.GstCreditNote.OriginalPeriodClosed(extraMonth)];
            }
        }

        return errors;
    }

    private static bool MarkFailing(ref bool failing)
    {
        failing = true;
        return false;
    }

    private static string? SqlStateOf(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { SqlState: { } sqlState })
            {
                return sqlState;
            }
        }

        return null;
    }
}
