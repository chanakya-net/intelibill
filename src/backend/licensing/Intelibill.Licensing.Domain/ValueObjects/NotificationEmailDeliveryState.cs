namespace Intelibill.Licensing.Domain.ValueObjects;

/// <summary>States of one email delivery, as stored in <c>notification_email_deliveries.state</c>.</summary>
public static class NotificationEmailStates
{
    public const string Pending = "Pending";
    public const string Leased = "Leased";
    public const string Sending = "Sending";
    public const string RetryPending = "RetryPending";
    public const string SmtpAccepted = "SmtpAccepted";
    public const string Uncertain = "Uncertain";
    public const string Suppressed = "Suppressed";
    public const string Failed = "Failed";
}

/// <summary>
/// The columns of one delivery that a lease transition reads or writes. <see cref="Reminder"/> is true for a
/// planned notice (a job) and false for a standalone mailbox proof; it never changes.
/// </summary>
public sealed record NotificationEmailDeliveryState(
    bool Reminder,
    string State,
    int Attempts,
    Guid? LeaseToken,
    DateTimeOffset? LeaseExpiresAt,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? OutcomeAt);

/// <summary>One append-only history row in <c>notification_email_events</c>, written with every state change.</summary>
public sealed record NotificationEmailEvent(int Attempt, string State, string Reason, DateTimeOffset RecordedAt);

/// <summary>A delivery's next column values and the history event that records the change.</summary>
public sealed record NotificationEmailTransition(NotificationEmailDeliveryState Next, NotificationEmailEvent Event);
