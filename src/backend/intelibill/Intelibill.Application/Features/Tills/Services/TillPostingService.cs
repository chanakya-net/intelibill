using ErrorOr;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces.Repositories;
using Intelibill.Domain.ValueObjects;
using TillErrors = Intelibill.Application.Common.Errors.Errors.Till;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Tills.Services;

/// <summary>
/// Uses the caller's transaction and previously acquired period fences; stages only. A source or movement is
/// staged only for a session that <see cref="AcquireAsync"/> locked, reloaded and found open in the same
/// transaction; that lock keeps a close out until the source commits.
/// </summary>
public sealed class TillPostingService(ITillRepository tills, IShopRepository shops, IBankAccountRepository banks,
    ITillSessionPolicy policy, IBusinessClock clock) : ITillPostingService
{
    private readonly Dictionary<Guid, Acquisition> _acquired = [];

    public async Task<ErrorOr<bool>> GateAsync(Guid shopId, CancellationToken ct = default)
    {
        var locked = await tills.LockSettingsReadAsync(shopId, ct);
        if (locked != RowLockOutcome.Acquired)
        {
            return locked == RowLockOutcome.TimedOut ? TillErrors.Busy : TillErrors.NotFound;
        }

        return await policy.IsEnabledAsync(shopId, ct);
    }

    public async Task<ErrorOr<TillSession?>> AcquireAsync(Guid shopId, Guid actorId, TillPostingContext? context,
        DateOnly sourceBusinessDate, CancellationToken ct = default)
    {
        var gate = await GateAsync(shopId, ct);
        if (gate.IsError)
        {
            return gate.Errors;
        }

        if (!gate.Value)
        {
            return context is null ? (TillSession?)null : TillErrors.Disabled;
        }

        if (context is null || context.SessionId == Guid.Empty)
        {
            return TillErrors.SessionRequired;
        }

        var session = await tills.GetSessionAsync(shopId, context.SessionId, ct);
        if (session is null)
        {
            return TillErrors.SessionNotFound;
        }

        var authorized = await policy.AuthorizeAsync(shopId, actorId, session.CashierId, context.OverrideReason, ct);
        if (authorized.IsError)
        {
            return authorized.Errors;
        }

        var outcome = await tills.LockSessionAsync(shopId, session.Id, ct);
        if (outcome != RowLockOutcome.Acquired)
        {
            return outcome == RowLockOutcome.TimedOut ? TillErrors.Busy : TillErrors.SessionNotFound;
        }

        session = await tills.ReloadSessionAsync(shopId, session.Id, ct);
        if (session is null)
        {
            return TillErrors.SessionNotFound;
        }

        authorized = await policy.AuthorizeAsync(shopId, actorId, session.CashierId, context.OverrideReason, ct);
        if (authorized.IsError)
        {
            return authorized.Errors;
        }

        var shop = await shops.GetByIdAsync(shopId, ct);
        if (shop is null)
        {
            return TillErrors.NotFound;
        }

        var date = policy.ValidateTradingDate(session, sourceBusinessDate, clock.Today(shop.BusinessTimeZoneId));
        if (date.IsError)
        {
            return date.Errors;
        }

        _acquired[session.Id] = new(session, actorId, context.OverrideReason?.Trim(), tills.CurrentTransactionId);
        return session;
    }

#pragma warning disable CA1062 // An explicit null guard on session and source would change exception behavior.
    public async Task<ErrorOr<Success>> AppendAsync(
        TillSession session,
        TillSourcePosting source,
        Guid actorId,
        CancellationToken ct = default)
    {
        if (!IsHeld(session, actorId, out var acquisition))
        {
            return TillErrors.Forbidden;
        }

        if (session.State != TillSessionState.Open)
        {
            return TillErrors.Closed;
        }

        if (ValidateSource(session, source) is { } sourceError)
        {
            return sourceError;
        }

        foreach (var line in source.Lines)
        {
            var valid = line.Validate();
            if (valid.IsError)
            {
                return valid.Errors;
            }

            if (line.BankAccountId is { } bankId && (await banks.GetByIdAsync(bankId, ct))?.ShopId != session.ShopId)
            {
                return Errors.Till.TenderReferenceInvalid;
            }
        }
        if (await tills.FindSourceAsync(session.ShopId, source.SourceType, source.SourceId, source.Purpose.Trim(), ct) is not null)
        {
            return TillErrors.DuplicateSource;
        }
        // Everything that can reject the posting is checked before the domain methods advance counters.
        var recorded = TillSourceRecord.Record(
            session,
            (source.SourceType, source.SourceId, source.Purpose),
            (source.OperationKey, actorId),
            (source.OccurredAt, clock.UtcNow),
            (source.Reason, acquisition.Override),
            new(source.StoreCreditIssued, source.StoreCreditRedeemed, source.ReceivableChange));
        if (recorded.IsError)
        {
            return recorded.Errors;
        }

        TillMovement? movement = null;
        if (source.Lines.Count == 1)
        {
            var result = TillMovement.Record(
                session,
                recorded.Value,
                1,
                (source.Lines[0], source.Direction),
                (actorId, clock.UtcNow),
                null);
            if (result.IsError)
            {
                throw new InvalidOperationException("A prevalidated till movement was rejected.");
            }

            movement = result.Value;
        }
        await tills.AddSourceAsync(recorded.Value, ct);
        if (movement is not null)
        {
            await tills.AddMovementAsync(movement, ct);
        }

        return Result.Success;
    }
#pragma warning restore CA1062

    private Error? ValidateSource(TillSession session, TillSourcePosting source)
    {
        if (source.Lines is null || source.Lines.Count > 1)
        {
            return TillErrors.MixedTenderUnsupported;
        }

        if (source.Lines.Any(line => line is null))
        {
            return TillErrors.TenderRequired;
        }

        if (source.Direction is not (1m or -1m)
            || !Enum.IsDefined(source.SourceType)
            || source.SourceId == Guid.Empty
            || string.IsNullOrWhiteSpace(source.Purpose)
            || source.Purpose.Length > 100
            || string.IsNullOrWhiteSpace(source.OperationKey)
            || source.OperationKey.Length > 128
            || source.Reason?.Length > 500
            || source.OccurredAt < session.OpenedAt
            || source.OccurredAt > clock.UtcNow
            || !TillMoney.IsValid(source.StoreCreditIssued)
            || !TillMoney.IsValid(source.StoreCreditRedeemed)
            || !TillMoney.IsValid(source.ReceivableChange))
        {
            return Errors.Till.SourceInvalid;
        }

        if (source.SourceType == TillMovementSource.ManualCash
            && (source.Lines.Count != 1 || source.Lines[0].Method != ReceiptTenderMethod.Cash || string.IsNullOrWhiteSpace(source.Reason)))
        {
            return Errors.Till.ReasonRequired;
        }

        return null;
    }

    /// <summary>
    /// The session lock ends with the transaction that took it, so an acquisition from an earlier, committed
    /// or rolled-back transaction no longer proves the session is open.
    /// </summary>
    private bool IsHeld(TillSession session, Guid actorId, out Acquisition acquisition) =>
        _acquired.TryGetValue(session.Id, out acquisition!)
        && ReferenceEquals(acquisition.Session, session)
        && acquisition.Actor == actorId
        && acquisition.Transaction == tills.CurrentTransactionId;

    private sealed record Acquisition(TillSession Session, Guid Actor, string? Override, Guid? Transaction);
}
