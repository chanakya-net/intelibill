using Intelibill.Licensing.Domain.Policies;
using Intelibill.Licensing.Domain.ValueObjects;

namespace Intelibill.Licensing.Domain.Unit.Tests;

/// <summary>
/// The claim, transition, retry and history reason rules of a notice email delivery, without a database. The
/// delivery integration tests prove the same rules end to end against PostgreSQL.
/// </summary>
public sealed class NotificationEmailDeliveryPolicyTests
{
    private static readonly DateTimeOffset Now = new(2028, 2, 1, 4, 30, 0, TimeSpan.Zero);
    private static readonly Guid Token = Guid.Parse("4b1b7a62-0f0e-4a4e-9a51-1d2c3b4a5f60");

    [Fact]
    public void ClaimLeasesAPendingDeliveryForSixtySeconds()
    {
        var pending = Delivery(NotificationEmailStates.Pending, attempts: 0) with { NextAttemptAt = Now };

        var claim = NotificationEmailDeliveryPolicy.Claim(pending, Now, Token);

        Assert.Equal(
            pending with
            {
                State = NotificationEmailStates.Leased,
                Attempts = 1,
                LastAttemptAt = Now,
                LeaseToken = Token,
                LeaseExpiresAt = Now.AddSeconds(60),
                NextAttemptAt = null,
            },
            claim.Next);
        Assert.Equal(new NotificationEmailEvent(1, NotificationEmailStates.Leased, "Leased", Now), claim.Event);
    }

    [Fact]
    public void ClaimRecordsAnExpiredSendAsUncertainAndAnExpiredLastLeaseAsFailed()
    {
        var sending = Live(NotificationEmailStates.Sending, attempts: 2) with { LeaseExpiresAt = Now };
        var leased = Live(NotificationEmailStates.Leased, attempts: 5) with { LeaseExpiresAt = Now };

        var uncertain = NotificationEmailDeliveryPolicy.Claim(sending, Now, Token);
        var failed = NotificationEmailDeliveryPolicy.Claim(leased, Now, Token);

        Assert.Equal((NotificationEmailStates.Uncertain, 2, (Guid?)null, Now), Outcome(uncertain));
        Assert.Equal("SendLeaseExpired", uncertain.Event.Reason);
        Assert.Equal((NotificationEmailStates.Failed, 5, (Guid?)null, Now), Outcome(failed));
        Assert.Equal("AttemptLimitReached", failed.Event.Reason);
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 60)]
    [InlineData(4, 240)]
    public void RetryWaitsThirtySecondsDoubledPerEarlierAttempt(int attempts, int seconds)
    {
        var change = Advance(Live(NotificationEmailStates.Leased, attempts), NotificationEmailStates.RetryPending);

        Assert.NotNull(change);
        Assert.Equal(NotificationEmailStates.RetryPending, change.Next.State);
        Assert.Equal(Now.AddSeconds(seconds), change.Next.NextAttemptAt);
        Assert.Null(change.Next.OutcomeAt);
        Assert.Equal(new NotificationEmailEvent(attempts, NotificationEmailStates.RetryPending, "BeforeSubmission", Now), change.Event);
    }

    [Theory]
    [InlineData("Leased", "AttemptLimitReached")]
    [InlineData("Sending", "SmtpRejected")]
    public void TheLastAttemptFailsInsteadOfRetrying(string from, string reason)
    {
        var change = Advance(Live(from, attempts: 5), NotificationEmailStates.RetryPending);

        Assert.NotNull(change);
        Assert.Equal((NotificationEmailStates.Failed, 5, (Guid?)null, Now), Outcome(change));
        Assert.Null(change.Next.NextAttemptAt);
        Assert.Equal(reason, change.Event.Reason);
    }

    [Theory]
    [InlineData("Leased", "Sending", null, "Sending")]
    [InlineData("Leased", "Failed", null, "Failed")]
    [InlineData("Sending", "SmtpAccepted", null, "SmtpAcknowledged")]
    [InlineData("Sending", "Uncertain", null, "AcknowledgementUnknown")]
    [InlineData("Sending", "Failed", null, "SmtpRejected")]
    [InlineData("Sending", "RetryPending", null, "SmtpRejected")]
    [InlineData("Sending", "RetryPending", "BeforeSubmission", "BeforeSubmission")]
    [InlineData("Sending", "Failed", "BeforeSubmission", "BeforeSubmission")]
    public void EveryTransitionRecordsItsReason(string from, string to, string? requested, string reason)
    {
        var change = Advance(Live(from, attempts: 2), to, requested);

        Assert.NotNull(change);
        Assert.Equal(to, change.Next.State);
        Assert.Equal(reason, change.Event.Reason);
        Assert.Equal(2, change.Event.Attempt);
        Assert.Equal(Now, change.Event.RecordedAt);
    }

    [Theory]
    [InlineData(true, "SourceNoLongerCurrent", "SourceNoLongerCurrent")]
    [InlineData(true, "RecipientIneligible", "RecipientIneligible")]
    [InlineData(true, "Unlisted", "Suppressed")]
    [InlineData(true, null, "Suppressed")]
    [InlineData(false, "SourceNoLongerCurrent", "AuthorityUnavailableForRecipient")]
    public void SuppressionRecordsAListedReasonForAReminderOnly(bool reminder, string? requested, string reason)
    {
        var change = Advance(Live(NotificationEmailStates.Leased, attempts: 1) with { Reminder = reminder },
            NotificationEmailStates.Suppressed, requested);

        Assert.NotNull(change);
        Assert.Equal((NotificationEmailStates.Suppressed, 1, (Guid?)null, Now), Outcome(change));
        Assert.Equal(reason, change.Event.Reason);
    }

    [Fact]
    public void SendingKeepsTheTokenAndRenewsTheLease()
    {
        var change = Advance(Live(NotificationEmailStates.Leased, attempts: 1), NotificationEmailStates.Sending);

        Assert.NotNull(change);
        Assert.Equal(Token, change.Next.LeaseToken);
        Assert.Equal(Now.AddSeconds(60), change.Next.LeaseExpiresAt);
        Assert.Null(change.Next.OutcomeAt);
    }

    [Fact]
    public void OnlyTheLiveTokenMayMoveTheDeliveryAlongAnAllowedChange()
    {
        var leased = Live(NotificationEmailStates.Leased, attempts: 1);

        Assert.Null(NotificationEmailDeliveryPolicy.Advance(
            leased, Guid.NewGuid(), NotificationEmailStates.Leased, NotificationEmailStates.Sending, Now, null));
        Assert.Null(Advance(leased with { LeaseExpiresAt = Now }, NotificationEmailStates.Sending));
        Assert.Null(NotificationEmailDeliveryPolicy.Advance(
            leased, Token, NotificationEmailStates.Sending, NotificationEmailStates.SmtpAccepted, Now, null));
        Assert.Null(Advance(leased, NotificationEmailStates.SmtpAccepted));
        Assert.Null(Advance(Live(NotificationEmailStates.Sending, attempts: 1), NotificationEmailStates.Suppressed));
        Assert.Null(Advance(Live(NotificationEmailStates.Sending, attempts: 1), NotificationEmailStates.Leased));
    }

    private static NotificationEmailTransition? Advance(
        NotificationEmailDeliveryState current,
        string to,
        string? reason = null) =>
        NotificationEmailDeliveryPolicy.Advance(current, Token, current.State, to, Now, reason);

    private static (string State, int Attempts, Guid? Token, DateTimeOffset? OutcomeAt) Outcome(
        NotificationEmailTransition change) =>
        (change.Next.State, change.Next.Attempts, change.Next.LeaseToken, change.Next.OutcomeAt);

    private static NotificationEmailDeliveryState Live(string state, int attempts) =>
        Delivery(state, attempts) with { LeaseToken = Token, LeaseExpiresAt = Now.AddSeconds(1) };

    private static NotificationEmailDeliveryState Delivery(string state, int attempts) =>
        new(true, state, attempts, null, null, null, attempts == 0 ? null : Now.AddMinutes(-1), null);
}
