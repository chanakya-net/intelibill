using Intelibill.Application.Features.Billing;

namespace Intelibill.Application.Unit.Tests.Features.Billing;

public sealed class BillingChangeSignalsTests
{
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Actor = Guid.NewGuid();
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);
    private readonly BillingChangeSignals _signals = new();

    [Fact]
    public async Task AChangeToTheWatchedAccountEndsTheWait()
    {
        var wait = BillingChangeSignals.WaitAsync(_signals.Current, Account, Actor, Long, CancellationToken.None);
        Assert.False(wait.IsCompleted);

        _signals.Publish(new BillingChangeSignal([Account], [], Catalogue: false, Everything: false));

        await wait.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task AChangePublishedBeforeTheWaitStartsIsNotLost()
    {
        var position = _signals.Current;
        _signals.Publish(new BillingChangeSignal([], [Actor], Catalogue: false, Everything: false));

        await BillingChangeSignals.WaitAsync(position, null, Actor, Long, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ChangesToOtherAccountsAndActorsDoNotEndTheWait()
    {
        var wait = BillingChangeSignals.WaitAsync(_signals.Current, Account, Actor, Long, CancellationToken.None);

        _signals.Publish(new BillingChangeSignal([Guid.NewGuid()], [Guid.NewGuid()], Catalogue: false, Everything: false));
        await Task.Delay(50);
        Assert.False(wait.IsCompleted);

        _signals.Publish(new BillingChangeSignal([], [], Catalogue: true, Everything: false));
        await wait.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ConnectingAndDisconnectingWakeEveryWatcher()
    {
        var wait = BillingChangeSignals.WaitAsync(_signals.Current, Account, Actor, Long, CancellationToken.None);
        _signals.SetConnected(true);
        await wait.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(_signals.Connected);

        wait = BillingChangeSignals.WaitAsync(_signals.Current, null, Actor, Long, CancellationToken.None);
        _signals.SetConnected(false);
        await wait.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(_signals.Connected);
    }

    [Fact]
    public async Task TheWaitEndsAtItsTimeoutAndIsCancelledWithItsToken()
    {
        await BillingChangeSignals.WaitAsync(_signals.Current, Account, Actor, TimeSpan.FromMilliseconds(20), CancellationToken.None)
            .WaitAsync(TimeSpan.FromSeconds(5));

        using var cancelled = new CancellationTokenSource();
        var wait = BillingChangeSignals.WaitAsync(_signals.Current, Account, Actor, Long, cancelled.Token);
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
    }
}
