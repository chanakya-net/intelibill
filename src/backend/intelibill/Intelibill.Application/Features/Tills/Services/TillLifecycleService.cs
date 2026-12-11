using ErrorOr;
using FluentValidation;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Tills.Commands.CreateTill;
using Intelibill.Application.Features.Tills.Commands.OpenTill;
using Intelibill.Application.Features.Tills.Commands.RecordTillCashMovement;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using TillErrors = Intelibill.Application.Common.Errors.Errors.Till;
using Intelibill.Application.Common.Errors;

namespace Intelibill.Application.Features.Tills.Services;

public sealed partial class TillLifecycleService(
    ITillRepository tills,
    IShopRepository shops,
    IUserRepository users,
    IOperationReceiptRepository receipts,
    ITillSessionPolicy policy,
    ITillPostingService posting,
    IFinancialOperationExecutor executor,
    IPostingPeriodPolicy periods,
    IUnitOfWork work,
    IBusinessClock clock,
    TillDtoBuilder builder,
    IShopLicenceFence licenceFence)
{
#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    public async Task<ErrorOr<TillDto>> CreateAsync(CreateTillCommand command, CancellationToken ct)
    {
        var validation = Validate(command, new CreateTillCommandValidator());
        if (validation.Count != 0)
        {
            return validation;
        }

        if (!IsManager(await shops.GetActiveRoleAsync(command.ActorUserId, command.ShopId, ct)))
        {
            return TillErrors.Forbidden;
        }

        var access = await ReceiptAccessAsync(
            command.ShopId,
            command.ActorUserId,
            FinancialOperationType.TillCreate,
            command.OperationKey,
            ct);
        if (access.IsError)
        {
            return access.Errors;
        }

        return await executor.ExecuteAsync<TillDto>(
            new(
                command.ShopId,
                FinancialOperationType.TillCreate,
                command.OperationKey.Trim())
            { SuspensionAction = LicenceAction.OperationalCapacity },
                command.ActorUserId, command.ShopId, FinancialOperationHasher.Compute(
                    new { command.ActorUserId, Name = command.Name.Trim() }),
                token => LockCatalogAndCreateAsync(command, token), ct);
    }
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    public async Task<ErrorOr<TillSessionDto>> OpenAsync(OpenTillCommand command, CancellationToken ct)
    {
        var validation = Validate(command, new OpenTillCommandValidator());
        if (validation.Count != 0)
        {
            return validation;
        }

        var auth = await policy.AuthorizeAsync(command.ShopId, command.ActorUserId, command.CashierId, command.OverrideReason, ct);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        var till = await tills.GetTillAsync(command.ShopId, command.TillId, ct);
        if (till is null)
        {
            return TillErrors.NotFound;
        }

        var access = await ReceiptAccessAsync(
            command.ShopId,
            command.ActorUserId,
            FinancialOperationType.TillOpen,
            command.OperationKey,
            ct);
        if (access.IsError)
        {
            return access.Errors;
        }

        return await executor.ExecuteAsync<TillSessionDto>(
            new(
                command.ShopId,
                FinancialOperationType.TillOpen,
                command.OperationKey.Trim())
            { SuspensionAction = LicenceAction.OperationalCapacity },
                command.ActorUserId,
                command.TillId,
                FinancialOperationHasher.Compute(
                    new
                    {
                        command.ActorUserId,
                        command.TillId,
                        command.CashierId,
                        OpeningFloat = FinancialOperationHasher.NormalizeAmount(command.OpeningFloat),
                        OverrideReason = command.OverrideReason?.Trim()
                    }),
                token => LockAndOpenTillAsync(command, till, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<TillDto>> LockCatalogAndCreateAsync(
        CreateTillCommand command,
        CancellationToken token)
    {
        var licence = await licenceFence.EnterAsync(command.ShopId, LicenceAction.OperationalCapacity, token);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } denied)
        {
            return denied;
        }

        var locked = await tills.LockCatalogAsync(command.ShopId, token);
        if (locked != RowLockOutcome.Acquired)
        {
            return LockError(locked);
        }

        if (!await policy.IsEnabledAsync(command.ShopId, token))
        {
            return TillErrors.Disabled;
        }

        if (!IsManager(await shops.GetActiveRoleAsync(command.ActorUserId, command.ShopId, token)))
        {
            return TillErrors.Forbidden;
        }

        if (
            (
                await tills.ListTillsAsync(command.ShopId, token)).Any(x => string.Equals(
                    x.Name,
                    command.Name.Trim(),
                    StringComparison.OrdinalIgnoreCase)))
        {
            return Errors.Till.NameExists;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } currentDenial)
        {
            return currentDenial;
        }

        var till = Till.Create(command.ShopId, command.Name, command.ActorUserId, clock.UtcNow);
        if (till.IsError)
        {
            return till.Errors;
        }

        await tills.AddTillAsync(till.Value, token);
        await work.SaveChangesAsync(token);
        return new TillDto(till.Value.Id, till.Value.Name);
    }

#pragma warning disable CA1062 // An explicit null guard on command would change exception behavior.
    public async Task<ErrorOr<TillSessionDto>> MoveAsync(RecordTillCashMovementCommand command, CancellationToken ct)
    {
        var validation = Validate(command, new RecordTillCashMovementCommandValidator());
        if (validation.Count != 0)
        {
            return validation;
        }

        var authorized = await AuthorizeSessionAsync(command.ShopId, command.ActorUserId, command.SessionId, command.OverrideReason, ct);
        if (authorized.IsError)
        {
            return authorized.Errors;
        }

        var access = await ReceiptAccessAsync(
            command.ShopId,
            command.ActorUserId,
            FinancialOperationType.TillCashMovement,
            command.OperationKey,
            ct);
        if (access.IsError)
        {
            return access.Errors;
        }

        return await executor.ExecuteAsync<TillSessionDto>(
            new(
                command.ShopId,
                FinancialOperationType.TillCashMovement,
                command.OperationKey.Trim())
            { SuspensionAction = LicenceAction.OperationalCapacity },
                command.ActorUserId,
                command.SessionId,
                FinancialOperationHasher.Compute(
                    new
                    {
                        command.ActorUserId,
                        command.SessionId,
                        command.Direction,
                        Amount = FinancialOperationHasher.NormalizeAmount(command.Amount),
                        Reason = command.Reason.Trim(),
                        command.ExpectedVersion,
                        OverrideReason = command.OverrideReason?.Trim()
                    }),
                token => LockAndMoveCashAsync(command, authorized, token), ct);
    }
#pragma warning restore CA1062

    private async Task<ErrorOr<TillSessionDto>> LockAndOpenTillAsync(
        OpenTillCommand command,
        Till till,
        CancellationToken token)
    {
        var licence = await licenceFence.EnterAsync(command.ShopId, LicenceAction.OperationalCapacity, token);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } denied)
        {
            return denied;
        }

        if (!await policy.IsEnabledAsync(command.ShopId, token))
        {
            return TillErrors.Disabled;
        }

        var shop = await shops.GetByIdAsync(command.ShopId, token);
        if (shop is null)
        {
            return TillErrors.NotFound;
        }

        var today = clock.Today(shop.BusinessTimeZoneId);
        var fence = await periods.AuthorizeForWriteAsync(command.ShopId, today, token);
        if (fence.IsError)
        {
            return fence.Errors;
        }

        var catalog = await tills.LockCatalogAsync(command.ShopId, token);
        if (catalog != RowLockOutcome.Acquired)
        {
            return LockError(catalog);
        }

        if (!await policy.IsEnabledAsync(command.ShopId, token))
        {
            return TillErrors.Disabled;
        }

        var locked = await tills.LockTillAsync(command.ShopId, command.TillId, token);
        if (locked != RowLockOutcome.Acquired)
        {
            return LockError(locked);
        }

        var cashier = await CheckOpeningCashierAsync(command, token);
        if (cashier.IsError)
        {
            return cashier.Errors;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } currentDenial)
        {
            return currentDenial;
        }

        var opened = TillSession.Open(command.ShopId, till.Id, command.CashierId, till.Name, cashier.Value, command.ActorUserId,
            clock.UtcNow, today, shop.BusinessTimeZoneId, command.OpeningFloat, command.OverrideReason);
        if (opened.IsError)
        {
            return opened.Errors;
        }

        await tills.AddSessionAsync(opened.Value, token);
        await work.SaveChangesAsync(token);
        return await builder.BuildAsync(opened.Value, token);
    }

    private async Task<ErrorOr<string>> CheckOpeningCashierAsync(
        OpenTillCommand command,
        CancellationToken token)
    {
        var auth = await policy.AuthorizeAsync(
            command.ShopId,
            command.ActorUserId,
            command.CashierId,
            command.OverrideReason,
            token);
        if (auth.IsError)
        {
            return auth.Errors;
        }

        if (await tills.GetOpenSessionAsync(command.ShopId, command.TillId, token) is not null)
        {
            return Errors.Till.AlreadyOpen;
        }

        var names = await users.GetDisplayNamesAsync(command.ShopId, [command.CashierId], token);
        if (!names.TryGetValue(command.CashierId, out var cashierName))
        {
            return TillErrors.Forbidden;
        }

        return cashierName;
    }

    private async Task<ErrorOr<TillSession>> AuthorizeSessionAsync(
        Guid shopId,
        Guid actorId,
        Guid sessionId,
        string? reason,
        CancellationToken ct,
        bool terminal = false)
    {
        if (await shops.GetActiveRoleAsync(actorId, shopId, ct) is null)
        {
            return TillErrors.Forbidden;
        }

        var session = await tills.GetSessionAsync(shopId, sessionId, ct);
        if (session is null)
        {
            return TillErrors.SessionNotFound;
        }

        var auth = terminal
            ? await AuthorizeTerminalAsync(shopId, actorId, session.CashierId, reason, ct)
            : await policy.AuthorizeAsync(shopId, actorId, session.CashierId, reason, ct);
        return auth.IsError ? auth.Errors : session;
    }

    private async Task<ErrorOr<TillSessionDto>> LockAndMoveCashAsync(
        RecordTillCashMovementCommand command,
        ErrorOr<TillSession> authorized,
        CancellationToken token)
    {
        var licence = await licenceFence.EnterAsync(command.ShopId, LicenceAction.OperationalCapacity, token);
        if (licence.IsError)
        {
            return licence.Errors;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } denied)
        {
            return denied;
        }

        if (!await policy.IsEnabledAsync(command.ShopId, token))
        {
            return TillErrors.Disabled;
        }

        var original = authorized.Value;
        var fence = await periods.AuthorizeForWriteAsync(command.ShopId, original.BusinessDate, token);
        if (fence.IsError)
        {
            return fence.Errors;
        }

        var acquired = await posting.AcquireAsync(
            command.ShopId,
            command.ActorUserId,
            new(command.SessionId, command.OverrideReason),
            original.BusinessDate,
            token);
        if (acquired.IsError)
        {
            return acquired.Errors;
        }

        var session = acquired.Value!;
        if (session.Version != command.ExpectedVersion)
        {
            return TillErrors.VersionConflict;
        }

        if (licence.Value.CurrentDecision().EnforcedDenial() is { } currentDenial)
        {
            return currentDenial;
        }

        var appended = await posting.AppendAsync(
            session,
            new(
                TillMovementSource.ManualCash,
                Guid.NewGuid(),
                command.Direction == 1m ? "cash-in" : "cash-out",
                [new(ReceiptTenderMethod.Cash, command.Amount, null, null, null, null)],
                command.Direction,
                clock.UtcNow,
                command.OperationKey.Trim(),
                command.Reason.Trim()),
            command.ActorUserId,
            token);
        if (appended.IsError)
        {
            return appended.Errors;
        }

        await work.SaveChangesAsync(token);
        return await builder.BuildAsync(session, token);
    }
    // Finalization preserves historical cashier facts even after that membership ends.
    // Trading and opening still require the active-cashier policy.
    private async Task<ErrorOr<Success>> AuthorizeTerminalAsync(
        Guid shopId,
        Guid actorId,
        Guid cashierId,
        string? reason,
        CancellationToken ct)
    {
        var role = await shops.GetActiveRoleAsync(actorId, shopId, ct);
        if (role is null)
        {
            return TillErrors.Forbidden;
        }

        if (actorId == cashierId)
        {
            return Result.Success;
        }

        if (!IsManager(role))
        {
            return TillErrors.CashierMismatch;
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 500)
        {
            return TillErrors.OverrideReasonRequired;
        }

        return Result.Success;
    }
    private async Task<ErrorOr<TillSession>> LockSessionAsync(Guid shopId, Guid sessionId, CancellationToken ct)
    {
        var locked = await tills.LockSessionAsync(shopId, sessionId, ct);
        if (locked != RowLockOutcome.Acquired)
        {
            return locked == RowLockOutcome.TimedOut ? TillErrors.Busy : TillErrors.SessionNotFound;
        }

        var session = await tills.ReloadSessionAsync(shopId, sessionId, ct);
        return session is null ? TillErrors.SessionNotFound : session;
    }
    private async Task<ErrorOr<Success>> ReceiptAccessAsync(
        Guid shopId,
        Guid actorId,
        FinancialOperationType type,
        string key,
        CancellationToken ct)
    {
        var receipt = await receipts.GetCompletedAsync(shopId, type, key.Trim(), ct);
        if (receipt is not null && receipt.ActorUserId != actorId && !IsManager(await shops.GetActiveRoleAsync(actorId, shopId, ct)))
        {
            return TillErrors.Forbidden;
        }

        return Result.Success;
    }
    private static bool IsManager(ShopRole? role) => role is ShopRole.Owner or ShopRole.Manager;
    private static Error LockError(RowLockOutcome outcome) => outcome == RowLockOutcome.TimedOut ? TillErrors.Busy : TillErrors.NotFound;
    private static List<Error> Validate<T>(T command, AbstractValidator<T> validator) =>
        validator.Validate(command).Errors.Select(x => Error.Validation(x.PropertyName, x.ErrorMessage)).ToList();
}
