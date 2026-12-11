using ErrorOr;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Payments;

public enum FulfilmentOutcome { AlreadyRecorded, Rejected, NeedsReview, Pending, Fulfilled }

/// <summary>
/// System act on verified funds, never on a caller: under the billing-account lock it commits the verified payment,
/// one paid term for the complete frozen package, its shop links, audit event and entitlement outbox snapshots in
/// one transaction. A payment already recorded for the attempt returns without writing again.
/// </summary>
public sealed partial class FulfilPaidOrderOperation(IPaymentStore store, ICheckoutOrderStore orders, IPaymentReviewStore reviews,
    IPaymentConfirmationStore confirmations, Changes.ApplyCapacityIncreaseOperation increases,
    Changes.IScheduledCapacityReductionStore reductions, TimeProvider lifecycle)
{
#pragma warning disable CA1062 // An explicit null guard on attempt would change exception behavior.
    public Task<ErrorOr<FulfilmentOutcome>> RunAsync(StoredPaymentAttempt attempt, PaymentObservation payment,
        CancellationToken ct) =>
        store.InAttemptScopeAsync<FulfilmentOutcome>(attempt.AccountId, attempt.AttemptId, true,
            token => ApplyAsync(attempt, payment, token), ct);
#pragma warning restore CA1062

    internal async Task<ErrorOr<FulfilmentOutcome>> ApplyAsync(StoredPaymentAttempt attempt, PaymentObservation payment,
        CancellationToken ct)
    {
        if (await store.HasVerifiedPaymentAsync(attempt.AttemptId, ct))
        {
            return FulfilmentOutcome.AlreadyRecorded;
        }

        if (!PaymentFulfilmentPolicy.Funds(attempt, payment))
        {
            var at = BillingAccountRules.StorageInstant(lifecycle.GetUtcNow());
            if (UnmatchedPaymentClassification.HasCaptureEvidence(payment) &&
                UnmatchedPaymentClassification.Discrepancy(attempt, payment, attempt.ProviderOrderReference) is { } mismatch &&
                !(payment.CapturedAt > at || payment.CreatedAt > at))
            {
                await reviews.RecordCaptureAsync(attempt, payment, mismatch, at, null, ct);
            }

            return FulfilmentOutcome.Rejected;
        }
        if (await orders.FindAsync(attempt.AccountId, attempt.OrderId, false, ct) is not { Quote: var quote })
        {
            return FulfilmentOutcome.Rejected;
        }

        // A proven capture time is the payment's effective time. A creation-only time proves just a lower bound, so the
        // verification instant bounds it from above and a renewal needs both bounds to agree.
        var proven = payment.CapturedAt is not null;
        var effective = BillingAccountRules.StorageInstant(payment.CapturedAt ?? payment.CreatedAt!.Value);
        var notBefore = proven ? attempt.CreatedAt : new DateTimeOffset(attempt.CreatedAt.Ticks / TimeSpan.TicksPerSecond *
            TimeSpan.TicksPerSecond, attempt.CreatedAt.Offset);
        // Give the account-fenced duplicate check the exact receipt identity before it counts competing funds.
        var verifiedAt = BillingAccountRules.StorageInstant(lifecycle.GetUtcNow());
        await store.RecordVerifiedAsync(attempt, payment, verifiedAt, ct);
        var decision = await DecideAsync(quote, effective,
            new PaymentEvidence(notBefore, UpperBound: !proven, Attempt: attempt.AttemptId, VerifiedAt: verifiedAt), ct);
        if (decision.Increase is { } change)
        {
            await increases.FundAsync(change, attempt.AttemptId, null, ct);
            await confirmations.IssueAsync(quote.AccountId, quote.OrderId, attempt.AttemptId, null, verifiedAt, ct);
            return FulfilmentOutcome.Pending;
        }
        if (decision.Reduction is { } funding)
        {
            await reductions.FundAsync(funding, attempt.AttemptId, null, verifiedAt, ct);
            await confirmations.IssueAsync(quote.AccountId, quote.OrderId, attempt.AttemptId, null, verifiedAt, ct);
            return FulfilmentOutcome.Pending;
        }
        if (decision.Term is null)
        {
            if (decision.Hold is { } hold)
            {
                await store.RecordRestorationHoldAsync(
                    quote.AccountId,
                    quote.OrderId,
                    (attempt.AttemptId, null),
                    proven ? effective : decision.At,
                    hold,
                    ct);
            }
            // Preserve both provider timestamps and the actual verification instant on their respective records.
            var observedAt = new[] { decision.At, payment.CapturedAt ?? decision.At, payment.CreatedAt ?? decision.At }.Max();
            await reviews.RecordCaptureAsync(attempt, payment, decision.ReviewReason!, observedAt, null, ct);
            await store.AppendEventAsync(attempt, PaymentEventKinds.PaidNeedsReview, null, decision.At, ct);
            await confirmations.IssueAsync(quote.AccountId, quote.OrderId, attempt.AttemptId, null, verifiedAt, ct);
            return FulfilmentOutcome.NeedsReview;
        }

        var fulfilled = await FulfilAsync(quote, decision, attempt, null, ct);
        if (fulfilled.IsError)
        {
            return fulfilled.Errors;
        }

        await confirmations.IssueAsync(quote.AccountId, quote.OrderId, attempt.AttemptId, null, verifiedAt, ct);
        return FulfilmentOutcome.Fulfilled;
    }

    /// <summary>
    /// Decides under the account lock. A renewal is judged against its accepted quote and the payment's verified
    /// effective time: a stale or superseded source, or a period that no longer matches the quote, needs review.
    /// </summary>
    internal Task<PaidOrderDecision> DecideAsync(CheckoutQuoteV1 quote, DateTimeOffset effectiveAt, CancellationToken ct) =>
        DecideAsync(quote, effectiveAt, default, ct);

    private readonly record struct PaymentEvidence(
        DateTimeOffset? NotBefore,
        bool UpperBound = false,
        PaymentRestorationHold? Retry = null,
        Guid? Attempt = null,
        ReviewRecoverySource? Recovery = null,
        DateTimeOffset? VerifiedAt = null);

    private async Task<PaidOrderDecision> DecideAsync(
        CheckoutQuoteV1 quote,
        DateTimeOffset effectiveAt,
        PaymentEvidence evidence,
        CancellationToken ct)
    {
        var (notBefore, upperBound, retry, attempt, recovery, verifiedAt) = evidence;
        var now = verifiedAt ?? BillingAccountRules.StorageInstant(lifecycle.GetUtcNow());
        if (await store.HasFulfilmentAsync(quote.AccountId, quote.OrderId, ct) ||
            retry is null && (await store.FindRestorationHoldAsync(quote.AccountId, quote.OrderId, ct) is not null ||
                await reviews.HasCompetingFundsAsync(quote.AccountId, quote.OrderId, attempt, recovery?.ReceiptId, recovery?.CaseId, ct)))
        {
            return new(null, [], now, "DuplicateFunds");
        }

        var ids = await orders.ShopIdsAsync(quote.AccountId, quote.OrderId, ct);
        var source = recovery?.Source ?? await CheckoutRenewalPolicy.SourceAsync(orders, quote, ct);
        if (source is null || recovery is null && !source.Matches(quote))
        {
            return new(null, [], now, "CoverageChanged");
        }

        if (effectiveAt < notBefore)
        {
            return new(null, [], now, "TermUnavailable");
        }

        var latestPossible = recovery?.LatestPossibleCaptureAt ?? (upperBound ? now : effectiveAt);
        if (quote.Increase is not null)
        {
            var command = recovery is null ? await increases.PrepareAsync(quote, effectiveAt, latestPossible, now, ct) : null;
            return new(null, [], now, command is null ? "CoverageChanged" : null, Increase: command);
        }
        if (quote.Reduction is { } red)
        {
            return await ReductionDecisionAsync(quote, red, source, (effectiveAt, latestPossible, now), recovery is not null, ct);
        }

        if (CheckoutRenewalPolicy.IsRenewal(quote))
        {
            return await RenewalDecisionAsync(quote, source, (effectiveAt, latestPossible, now), ids, ct);
        }

        // Qualify the accepted quote using the earliest possible capture. Persist the same effective
        // instant as the verified payment so restoration retries retain the original evidence.
        return await DecideFreshAsync(quote, source, ids, (effectiveAt, latestPossible, now), retry, ct);
    }

    private async Task<PaidOrderDecision> DecideFreshAsync(
        CheckoutQuoteV1 quote,
        CheckoutSource source,
        Guid[] ids,
        (DateTimeOffset EarliestCaptureAt, DateTimeOffset EffectiveAt, DateTimeOffset Now) timing,
        PaymentRestorationHold? retry,
        CancellationToken ct)
    {
        var (earliestCaptureAt, effectiveAt, now) = timing;
        if (CheckoutRenewalPolicy.FreshTerm(quote, source, earliestCaptureAt, now) is not { } fresh)
        {
            return new(null, [], now, "TermUnavailable");
        }

        if (CheckoutRenewalPolicy.IsPlanSwitch(quote) && !CheckoutRenewalPolicy.WindowOpen(quote, effectiveAt))
        {
            return new(null, [], now, "TermUnavailable");
        }

        if (await orders.HasConflictingPaidCoverageAsync(quote.AccountId, ids, quote.TermId, fresh.Term.StartsAt, fresh.Term.EndsAt, ct))
        {
            return new(null, [], now, "CoverageChanged");
        }

        var evidence = await store.ReadRestorationEvidenceAsync(quote.AccountId, now, ct);
        if (evidence.State != PaymentRestorationState.Ready || retry is not null && !evidence.Resolves(retry))
        {
            return new(null, [], now, "RestorationPending", Hold: evidence);
        }

        var renewal = quote.TermId is { } prior ? new RenewalProvenance(prior, effectiveAt, 0) : null;
        return new(fresh.Term, ids, now, null, renewal, new(evidence, fresh.Kind, effectiveAt));
    }

#pragma warning disable CA1062 // An explicit null guard on attempt would change exception behavior.
    public Task<ErrorOr<FulfilmentOutcome>> RetryAsync(StoredPaymentAttempt attempt, CancellationToken ct) =>
        store.InAttemptScopeAsync<FulfilmentOutcome>(attempt.AccountId, attempt.AttemptId, true, async token =>
        {
            var retried = await RetryLockedAsync(attempt.AccountId, attempt.OrderId, attempt, null, token);
            if (retried.IsError)
            {
                return retried.Errors;
            }

            return retried.Value ? FulfilmentOutcome.Fulfilled : FulfilmentOutcome.AlreadyRecorded;
        }, ct);
#pragma warning restore CA1062

    /// <summary>True when a held payment was fulfilled now; false when there is nothing it may fulfil yet.</summary>
    internal async Task<ErrorOr<bool>> RetryLockedAsync(Guid account, Guid order, StoredPaymentAttempt? attempt, Guid? receipt,
        CancellationToken ct)
    {
        if (await store.FindRestorationHoldAsync(account, order, ct) is not { } hold ||
            hold.AttemptId != attempt?.AttemptId || hold.ManualReceiptId != receipt ||
            await orders.FindAsync(account, order, false, ct) is not { Quote: var quote })
        {
            return false;
        }

        if (await reviews.HasCompetingFundsAsync(account, order, attempt?.AttemptId, receipt, null, ct))
        {
            return false;
        }

        var decision = await DecideAsync(quote, hold.EffectiveAt, new PaymentEvidence(attempt?.CreatedAt, Retry: hold), ct);
        if (decision.Term is null)
        {
            return false;
        }

        var fulfilled = await FulfilAsync(quote, decision, attempt, receipt, ct);
        if (fulfilled.IsError)
        {
            return fulfilled.Errors;
        }

        return true;
    }

    private async Task<PaidOrderDecision> RenewalDecisionAsync(
        CheckoutQuoteV1 quote,
        CheckoutSource source,
        (DateTimeOffset EffectiveAt, DateTimeOffset LatestPossible, DateTimeOffset Now) timing,
        Guid[] ids,
        CancellationToken ct)
    {
        var (effectiveAt, latestPossible, now) = timing;
        if (!await CheckoutRenewalPolicy.ReplacementCurrentAsync(orders, quote, now, ct))
        {
            return new(null, [], now, "CoverageChanged");
        }

        if (source.Prior is not { } prior ||
            CheckoutRenewalPolicy.Successor(quote, prior, effectiveAt, now, out var grace) is not { } successor)
        {
            return new(null, [], now, "TermUnavailable");
        }

        if (latestPossible != effectiveAt &&
            (CheckoutRenewalPolicy.Successor(quote, prior, latestPossible, now, out var late) is null || late != grace))
        {
            return new(null, [], now, "CaptureTimeUnproven");
        }

        if (await orders.HasConflictingPaidCoverageAsync(quote.AccountId, ids, quote.TermId, successor.StartsAt, successor.EndsAt, ct))
        {
            return new(null, [], now, "CoverageChanged");
        }

        return new(successor, ids, now, null, new(quote.TermId!.Value, latestPossible, grace));
    }

    private async Task<PaidOrderDecision> ReductionDecisionAsync(
        CheckoutQuoteV1 quote,
        CapacityReductionOrderV1 red,
        CheckoutSource source,
        (DateTimeOffset EffectiveAt, DateTimeOffset LatestPossible, DateTimeOffset Now) timing,
        bool isRecovery,
        CancellationToken ct)
    {
        var (effectiveAt, latestPossible, now) = timing;
        if (isRecovery || source.Prior is not { } prior || !await orders.ReductionOrderCurrentAsync(quote, now, ct))
        {
            return new(null, [], now, "CoverageChanged");
        }

        if (!CheckoutRenewalPolicy.ReductionTiming(quote, prior, effectiveAt, now, out var grace))
        {
            return new(null, [], now, "TermUnavailable");
        }

        if (latestPossible != effectiveAt &&
            (!CheckoutRenewalPolicy.ReductionTiming(quote, prior, latestPossible, now, out var late) || late != grace))
        {
            return new(null, [], now, "CaptureTimeUnproven");
        }

        return new(null, [], now, null, Reduction: new(quote.AccountId, red.ScheduleId, quote.OrderId, latestPossible, grace));
    }

    internal Task<ErrorOr<Success>> FulfilAsync(CheckoutQuoteV1 quote, PaidOrderDecision decision, StoredPaymentAttempt? attempt,
        Guid? manualReceipt, CancellationToken ct) =>
        store.FulfilAsync(new(quote.AccountId, quote.OrderId, attempt, manualReceipt, quote.AmountPaise, quote.Currency,
            decision.Term!, quote.PlanVersionId, quote.MembersPerShop, quote.DevelopmentFixture, decision.Shops, decision.At,
            decision.Renewal, decision.Fresh, quote.Replacement, quote.PlanSwitch), ct);

    internal sealed record PaidOrderDecision(PaidTerm? Term, Guid[] Shops, DateTimeOffset At, string? ReviewReason,
        RenewalProvenance? Renewal = null, FreshPaymentTerm? Fresh = null, PaymentRestorationEvidence? Hold = null,
        CapacityReservationV1? Increase = null, Changes.ReductionFunding? Reduction = null);
}

public static class PaymentFulfilmentPolicy
{
    public const string Version = "payment-fulfilment/1";

#pragma warning disable CA1062 // An explicit null guard on attempt and payment would change exception behavior.
    /// <summary>
    /// Exactly the full captured amount, in the expected currency, on the pinned account and on the provider order the
    /// attempt's recorded session names. An attempt without a session has no provider order a capture could fund.
    /// </summary>
    public static bool Funds(StoredPaymentAttempt attempt, PaymentObservation payment) =>
        payment.State == ObservedPaymentState.Captured && payment.Pin == attempt.Pin &&
        payment.AmountPaise == attempt.AmountPaise && payment.Currency == attempt.Currency &&
        attempt.ProviderOrderReference is not null && payment.ProviderOrderReference == attempt.ProviderOrderReference &&
        payment.ProviderPaymentReference is { Length: > 0 and <= 120 } && (payment.CapturedAt ?? payment.CreatedAt) is not null;
#pragma warning restore CA1062
}
