namespace Intelibill.Application.Features.Billing;

public sealed class BillingChangeHintOptions
{
    public const string Section = "BillingChangeHints";

    /// <summary>Holds one connection to Licensing that announces committed billing changes.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>While that connection is up, an open billing stream still rereads its stamps this often.</summary>
    public int IdleRecheckSeconds { get; init; } = 300;

    /// <summary>Restricts the connection transports, by name. Empty uses the client default.</summary>
    public string? Transports { get; init; }

    public TimeSpan IdleRecheck => TimeSpan.FromSeconds(Math.Clamp(IdleRecheckSeconds, 2, 3600));
}

/// <summary>The scopes of a committed billing change, or everything when the hint connection opens or drops.</summary>
public sealed record BillingChangeSignal(
    IReadOnlyCollection<Guid> Accounts,
    IReadOnlyCollection<Guid> Actors,
    bool Catalogue,
    bool Everything)
{
    public static BillingChangeSignal All { get; } = new([], [], Catalogue: false, Everything: true);

    public bool Concerns(Guid? account, Guid actor) =>
        Everything || Catalogue || Actors.Contains(actor) || (account is { } id && Accounts.Contains(id));
}

/// <summary>
/// Tells open billing streams on this replica that Licensing committed a change, so they need not poll for one.
/// A signal carries no billing data: the stream answers with its ordinary authorised change-stamp read.
/// </summary>
public sealed class BillingChangeSignals
{
    private Position _head = new();
    private volatile bool _connected;

    /// <summary>True while the hint connection is up. When false, streams poll at their original pace.</summary>
    public bool Connected => _connected;

    /// <summary>Take this before reading stamps, so a change committed during the read still ends the wait.</summary>
    public Position Current => Volatile.Read(ref _head);

    public void Publish(BillingChangeSignal signal)
    {
        var next = new Position();
        Interlocked.Exchange(ref _head, next).Complete(signal, next);
    }

    /// <summary>Every stream rereads: changes may have been missed while the connection was down.</summary>
    public void SetConnected(bool connected)
    {
        _connected = connected;
        Publish(BillingChangeSignal.All);
    }

    /// <summary>Returns when a signal after <paramref name="position"/> concerns the watcher, or at the timeout.</summary>
    public static async Task WaitAsync(Position position, Guid? account, Guid actor, TimeSpan timeout, CancellationToken ct)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timer = Task.Delay(timeout, stop.Token);
        try
        {
            while (true)
            {
                var next = position.Next;
                if (await Task.WhenAny(next, timer) == timer)
                {
                    await timer;
                    return;
                }

                var (signal, following) = await next;
                if (signal.Concerns(account, actor))
                {
                    return;
                }

                position = following;
            }
        }
        finally
        {
            await stop.CancelAsync();
        }
    }

    public sealed class Position
    {
        private readonly TaskCompletionSource<(BillingChangeSignal Signal, Position Following)> _next =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task<(BillingChangeSignal Signal, Position Following)> Next => _next.Task;

        internal void Complete(BillingChangeSignal signal, Position following) => _next.SetResult((signal, following));
    }
}
