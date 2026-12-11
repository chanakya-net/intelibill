using Intelibill.Licensing.Domain.ValueObjects;
using static Intelibill.Licensing.Domain.ValueObjects.NotificationEmailStates;

namespace Intelibill.Licensing.Domain.Policies;

/// <summary>
/// Lease, retry and history policy for one notice email delivery. A worker claims a due delivery for
/// <see cref="LeaseDuration"/>; claiming an expired <c>Sending</c> lease records <c>Uncertain</c> instead, because SMTP
/// may already have accepted the message, and claiming at <see cref="AttemptLimit"/> fails the delivery. While the
/// lease is live, only its token may advance it, and only along <c>Leased</c> → <c>Sending</c>, <c>Suppressed</c>,
/// <c>Failed</c>, <c>RetryPending</c> or <c>Sending</c> → <c>SmtpAccepted</c>, <c>Uncertain</c>, <c>Failed</c>,
/// <c>RetryPending</c>. A retry waits <see cref="FirstRetryDelay"/> doubled for every earlier attempt; the last
/// attempt fails instead. Every change produces exactly one history event.
/// </summary>
public static class NotificationEmailDeliveryPolicy
{
    public const int AttemptLimit = 5;
    public const string BeforeSubmission = "BeforeSubmission";
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(30);

    /// <summary>Reasons a planned notice may be suppressed with; any other reason is recorded as <c>Suppressed</c>.</summary>
    private static readonly string[] SuppressionReasons =
        ["ScopeClosed", "SourceNoLongerCurrent", "WindowElapsed", "RestrictionChanged", "RecipientIneligible"];

#pragma warning disable CA1062 // An explicit null guard on current would change exception behavior.
    /// <summary>Claims a due delivery the caller has locked: pending, due for retry, or with an expired lease.</summary>
    public static NotificationEmailTransition Claim(NotificationEmailDeliveryState current, DateTimeOffset now, Guid token)
    {
        if (current.State == Sending || current.Attempts == AttemptLimit)
        {
            var outcome = current with
            {
                State = current.State == Sending ? Uncertain : Failed,
                LeaseToken = null,
                LeaseExpiresAt = null,
                NextAttemptAt = null,
                OutcomeAt = now,
            };
            return Record(current, outcome, now, requestedReason: null);
        }

        var leased = current with
        {
            State = Leased,
            Attempts = current.Attempts + 1,
            LastAttemptAt = now,
            LeaseToken = token,
            LeaseExpiresAt = now + LeaseDuration,
            NextAttemptAt = null,
            OutcomeAt = null,
        };
        return Record(current, leased, now, requestedReason: null);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on current would change exception behavior.
    /// <summary>
    /// Moves a live lease from <paramref name="from"/> to <paramref name="to"/>, or returns null when the delivery is no
    /// longer in that state, the token is stale, the lease has expired or the change is not allowed.
    /// <paramref name="reason"/> names why a notice was suppressed or why a send stopped before submission.
    /// </summary>
    public static NotificationEmailTransition? Advance(
        NotificationEmailDeliveryState current,
        Guid token,
        string from,
        string to,
        DateTimeOffset now,
        string? reason)
    {
        if (current.State != from || current.LeaseToken != token || !(current.LeaseExpiresAt > now) || !IsAllowed(from, to))
        {
            return null;
        }

        var state = to == RetryPending && current.Attempts == AttemptLimit ? Failed : to;
        var next = current with
        {
            State = state,
            LeaseToken = state == Sending ? token : null,
            LeaseExpiresAt = state == Sending ? now + LeaseDuration : null,
            NextAttemptAt = state == RetryPending ? now + RetryDelay(current.Attempts) : null,
            OutcomeAt = state is Sending or RetryPending ? null : now,
        };
        return Record(current, next, now, reason);
    }
#pragma warning restore CA1062

    public static TimeSpan RetryDelay(int attempts) => FirstRetryDelay * (1 << (attempts - 1));

    private static bool IsAllowed(string from, string to) => from switch
    {
        Leased => to is Sending or Suppressed or Failed or RetryPending,
        Sending => to is SmtpAccepted or Uncertain or Failed or RetryPending,
        _ => false,
    };

    private static NotificationEmailTransition Record(
        NotificationEmailDeliveryState current,
        NotificationEmailDeliveryState next,
        DateTimeOffset now,
        string? requestedReason) =>
        new(next, new(next.Attempts, next.State, Reason(current, next, now, requestedReason), next.OutcomeAt ?? now));

    private static string Reason(
        NotificationEmailDeliveryState current,
        NotificationEmailDeliveryState next,
        DateTimeOffset now,
        string? requested)
    {
        var stoppedSending = current.State == Sending && next.State is RetryPending or Failed;
        return next.State switch
        {
            Uncertain => current.LeaseExpiresAt <= now ? "SendLeaseExpired" : "AcknowledgementUnknown",
            SmtpAccepted => "SmtpAcknowledged",
            Suppressed when next.Reminder => requested is { } chosen && SuppressionReasons.Contains(chosen) ? chosen : Suppressed,
            _ when stoppedSending && requested == BeforeSubmission => BeforeSubmission,
            Suppressed => "AuthorityUnavailableForRecipient",
            _ when stoppedSending => "SmtpRejected",
            Failed when next.Attempts == AttemptLimit => "AttemptLimitReached",
            RetryPending => BeforeSubmission,
            _ => next.State,
        };
    }
}
