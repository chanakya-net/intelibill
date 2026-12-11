using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Security;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Intelibill.Integration.Tests;

public sealed partial class RefreshRotationConcurrencyTests
{
    // ── Security actions overlapping a renewal ──────────────────────────────────

    public enum Winner
    {
        Refresh,
        SecurityAction,
    }

    /// <summary>
    /// Sign-out and a renewal of the same credential, in both orders. If the renewal commits first,
    /// sign-out arrives holding a credential that was just used and ends the session as a replay;
    /// if sign-out commits first, the renewal finds its credential revoked. Either way, once sign-out
    /// has answered nothing in the chain works.
    /// </summary>
    [Theory]
    [InlineData(Winner.Refresh)]
    [InlineData(Winner.SecurityAction)]
    public async Task LogoutRacingRefresh_NoSurvivingSuccessor(Winner winner)
    {
        using var client = Client();
        var signedIn = await EnrollAsync(client, Email());

        if (winner == Winner.Refresh)
        {
            var held = Barrier.HoldBeforeCommit();
            var refresh = RefreshAsync(client, signedIn.RefreshToken);
            await held.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

            var signOut = SignOutAsync(client, signedIn.RefreshToken);
            await WaitForLockWaiterAsync();
            held.Release();

            var renewed = await refresh;
            Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await signOut).StatusCode);
            await AssertNothingSurvivesAsync(
                signedIn.UserId,
                client,
                signedIn,
                SignedIn.From(await renewed.Content.ReadFromJsonAsync<JsonElement>()));
        }
        else
        {
            var held = Barrier.HoldBeforeLock();
            var refresh = RefreshAsync(client, signedIn.RefreshToken);
            await held.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

            Assert.Equal(HttpStatusCode.NoContent, (await SignOutAsync(client, signedIn.RefreshToken)).StatusCode);
            held.Release();

            Assert.Equal(HttpStatusCode.Unauthorized, (await refresh).StatusCode);
            Assert.Equal(0, await SuccessorCountAsync(signedIn.RefreshToken));
            await AssertNothingSurvivesAsync(signedIn.UserId, client, signedIn);
        }
    }

    /// <summary>
    /// Password recovery and a renewal, in both orders. Recovery ends every device; a renewal that
    /// committed just before it must not leave its successor behind, and one that arrives after it
    /// must find the account moved on.
    /// </summary>
    [Theory]
    [InlineData(Winner.Refresh)]
    [InlineData(Winner.SecurityAction)]
    public async Task ResetRacingRefresh_NoSurvivingSuccessor(Winner winner)
    {
        using var client = Client();
        var email = Email();
        var signedIn = await EnrollAsync(client, email);
        var resetToken = await RequestResetTokenAsync(client, email);

        if (winner == Winner.Refresh)
        {
            var held = Barrier.HoldBeforeCommit();
            var refresh = RefreshAsync(client, signedIn.RefreshToken);
            await held.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

            var reset = ConfirmResetAsync(client, email, resetToken);
            await WaitForLockWaiterAsync();
            held.Release();

            var renewed = await refresh;
            Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await reset).StatusCode);
            await AssertNothingSurvivesAsync(
                signedIn.UserId,
                client,
                signedIn,
                SignedIn.From(await renewed.Content.ReadFromJsonAsync<JsonElement>()));
        }
        else
        {
            var held = Barrier.HoldBeforeLock();
            var refresh = RefreshAsync(client, signedIn.RefreshToken);
            await held.Reached.Task.WaitAsync(TimeSpan.FromSeconds(20));

            Assert.Equal(HttpStatusCode.OK, (await ConfirmResetAsync(client, email, resetToken)).StatusCode);
            held.Release();

            Assert.Equal(HttpStatusCode.Unauthorized, (await refresh).StatusCode);
            Assert.Equal(0, await SuccessorCountAsync(signedIn.RefreshToken));
            await AssertNothingSurvivesAsync(signedIn.UserId, client, signedIn);
        }
    }

    private sealed record SignedIn(
        Guid UserId,
        Guid SessionId,
        string AccessToken,
        string RefreshToken,
        DateTimeOffset RefreshTokenExpiresAt)
    {
        public static SignedIn From(JsonElement body) => new(
            body.GetProperty("user").GetProperty("id").GetGuid(),
            body.GetProperty("sessionId").GetGuid(),
            body.GetProperty("accessToken").GetString()!,
            body.GetProperty("refreshToken").GetString()!,
            body.GetProperty("refreshTokenExpiresAt").GetDateTimeOffset());
    }

    /// <summary>The system clock until frozen; then exactly the frozen instant, every time.</summary>
    internal sealed class FreezableClock : TimeProvider
    {
        private DateTimeOffset? _frozen;

        public void Freeze(DateTimeOffset at) => _frozen = at;

        public override DateTimeOffset GetUtcNow() => _frozen ?? System.GetUtcNow();
    }

    /// <summary>Every log entry the app writes, rendered with its structured values.</summary>
    internal sealed class LogCapture : ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _entries = new();

        public IReadOnlyCollection<string> Entries => _entries.ToArray();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string category, ConcurrentQueue<string> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var values = state is IEnumerable<KeyValuePair<string, object?>> pairs
                    ? string.Join(";", pairs.Select(x => $"{x.Key}={x.Value}"))
                    : string.Empty;
                entries.Enqueue($"{logLevel}|{category}|{formatter(state, exception)}|{values}|{exception}");
            }
        }
    }

    /// <summary>
    /// Holds requests at one of two points: on the way into the account lock, after the credential
    /// has been looked up but before anything is locked; or on the way into commit, holding every
    /// lock the transition took. One-shot: once the named number of requests have arrived it
    /// disarms, so the competing request passes straight through.
    /// </summary>
    internal sealed class RotationBarrier
    {
        private readonly Lock _gate = new();
        private Pause? _beforeLock;
        private Pause? _beforeCommit;

        public Pause HoldBeforeLock(int parties = 1)
        {
            lock (_gate)
            {
                return _beforeLock = new Pause(parties);
            }
        }

        public Pause HoldBeforeCommit()
        {
            lock (_gate)
            {
                return _beforeCommit = new Pause(1);
            }
        }

        public Task AtLockAsync() => Arrive(ref _beforeLock);

        public Task AtCommitAsync() => Arrive(ref _beforeCommit);

        private Task Arrive(ref Pause? slot)
        {
            Pause? pause;
            lock (_gate)
            {
                pause = slot;
                if (pause is null)
                {
                    return Task.CompletedTask;
                }

                if (pause.ArriveAndCheckFull())
                {
                    slot = null;
                }
            }

            return pause.WaitAsync();
        }
    }

    internal sealed class Pause(int parties)
    {
        private int _remaining = parties;

        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource Released { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => Released.TrySetResult();

        internal bool ArriveAndCheckFull()
        {
            _remaining--;
            if (_remaining > 0)
            {
                return false;
            }

            Reached.TrySetResult();
            return true;
        }

        internal Task WaitAsync() => Released.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private sealed class BarrierAuthSessionRepository(IAuthSessionRepository inner, RotationBarrier barrier) : IAuthSessionRepository
    {
        public Task<IAsyncDisposable> BeginAsync(CancellationToken ct) => inner.BeginAsync(ct);

        public async Task<UserAuthority?> LockUserAuthorityAsync(Guid userId, CancellationToken ct)
        {
            await barrier.AtLockAsync();
            return await inner.LockUserAuthorityAsync(userId, ct);
        }

        public Task AddAsync(AuthSession session, CancellationToken ct) => inner.AddAsync(session, ct);

        public Task<AuthSession?> FindAsync(Guid userId, Guid sessionId, CancellationToken ct) => inner.FindAsync(userId, sessionId, ct);

        public Task<AuthSession?> LockAsync(Guid userId, Guid sessionId, CancellationToken ct) => inner.LockAsync(userId, sessionId, ct);

        public Task<IReadOnlyList<AuthSession>> ListAsync(Guid userId, CancellationToken ct) => inner.ListAsync(userId, ct);

        public Task<int> RevokeAllAsync(Guid userId, Guid? exceptSessionId, string reason, DateTimeOffset now, CancellationToken ct) =>
            inner.RevokeAllAsync(userId, exceptSessionId, reason, now, ct);

        public Task RevokeAsync(AuthSession session, string reason, DateTimeOffset now, CancellationToken ct) =>
            inner.RevokeAsync(session, reason, now, ct);

        public async Task<bool> CommitAsync(CancellationToken ct)
        {
            await barrier.AtCommitAsync();
            return await inner.CommitAsync(ct);
        }
    }
}
