namespace Intelibill.Licensing.Domain.Policies;

/// <summary>
/// The forward-only lifecycle of one scheduled capacity reduction (<c>scheduled_capacity_reductions.state</c>). A
/// schedule starts <see cref="Scheduled"/> and becomes <see cref="Funded"/> once its renewal order is paid. A funded
/// schedule, or one whose drift the owner resolved, is <see cref="Applying"/> while a reservation is with the merchant;
/// the merchant's receipt then makes it <see cref="Applied"/>, <see cref="NeedsResolution"/> or <see cref="NeedsReview"/>.
/// A funded schedule whose source changed before it was due also needs review. <see cref="Applied"/> and
/// <see cref="NeedsReview"/> are final.
/// </summary>
public static class ScheduledReductionLifecycle
{
    public const string Scheduled = "Scheduled";
    public const string Funded = "Funded";
    public const string Applying = "Applying";
    public const string Applied = "Applied";
    public const string NeedsResolution = "NeedsResolution";
    public const string NeedsReview = "NeedsReview";

    private static readonly HashSet<(string From, string To)> Moves =
    [
        (Scheduled, Funded),
        (Funded, Applying),
        (Funded, NeedsReview),
        (NeedsResolution, Applying),
        (Applying, Applied),
        (Applying, NeedsResolution),
        (Applying, NeedsReview),
    ];

    public static bool CanMove(string from, string to) => Moves.Contains((from, to));

    /// <summary>
    /// The state a guarded update must find the row in to move it to <paramref name="to"/>. Throws when the lifecycle
    /// does not allow that move, so no writer can express a backward or skipped transition.
    /// </summary>
    public static string From(string from, string to) => CanMove(from, to)
        ? from
        : throw new InvalidOperationException($"A scheduled reduction cannot move from {from} to {to}.");
}
