using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Features.Expiry;
using ErrorOr;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Posting;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.Inventory.DTOs;
using Intelibill.Application.Features.Inventory.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Intelibill.Infrastructure.Services.StockIntake;

/// <summary>
/// Runs each intake row in its own DI scope, so a row's tracked entities, caches and any
/// aborted transaction die with that scope and never reach the next row.
/// </summary>
/// <remarks>
/// <para>
/// The scope resolves the request's session context through <c>IHttpContextAccessor</c> like any
/// other scope in the request, so every row's connection carries the same RLS identity.
/// </para>
/// </remarks>
[LicenceAction(LicenceAction.NewTrading)]
internal sealed partial class InboundRowExecutor(
    IServiceScopeFactory scopeFactory,
    ILogger<InboundRowExecutor> logger) : IInboundRowExecutor
{
    public async Task<ErrorOr<AddInventoryResultDto>> ExecuteAsync(
        Guid shopId,
        Guid actorUserId,
        InboundRowOperation operation,
        InboundInventoryLineInput row,
        SessionClaims? session,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var processor = services.GetRequiredService<IInboundInventoryLineProcessor>();
        var unitOfWork = services.GetRequiredService<IUnitOfWork>();
        var access = services.GetRequiredService<StockIntakeAccess>();
        if (await access.CheckAuthorityAsync(actorUserId, shopId, session, cancellationToken) is { } denied)
        {
            return denied;
        }

        var attempt = new IntakeAttempt(services, access, (processor, unitOfWork), (actorUserId, shopId, session), row, logger);

        // Only a failure inside the action is reported as retryable: the executor has not yet
        // committed and rolls the row back. A failure while reserving, completing or committing the
        // receipt, or while replaying it, may follow a commit, so it propagates (500) and the client
        // resends the same keys instead of trusting a "nothing saved" it cannot rely on.
        var executor = services.GetRequiredService<IFinancialOperationExecutor>();
        return await executor.ExecuteAsync(
            new FinancialOperationScope(shopId, FinancialOperationType.BulkIntakeRow, operation.Key)
            {
                RecheckReplayAuthority = ct => access.CheckAuthorityAsync(actorUserId, shopId, session, ct),
                RecheckBeforeCommit = attempt.CheckWriteAsync,
            },
            actorUserId,
            shopId,
            operation.RequestHash,
            attempt.ReceiveRetryablyAsync,
            cancellationToken);
    }

    // One admission lease is shared by the row write and the executor's final authority check.
    private sealed class IntakeAttempt(
        IServiceProvider services,
        StockIntakeAccess access,
        (IInboundInventoryLineProcessor Processor, IUnitOfWork UnitOfWork) writer,
        (Guid ActorUserId, Guid ShopId, SessionClaims? Session) caller,
        InboundInventoryLineInput row,
        ILogger<InboundRowExecutor> logger)
    {
        private ShopLicenceLease _lease;

        public async Task<ErrorOr<AddInventoryResultDto>> ReceiveRetryablyAsync(CancellationToken ct)
        {
            try
            {
                return await ReceiveAsync(ct);
            }
            catch (Exception exception) when (!ct.IsCancellationRequested)
            {
                // The row ran inside the executor's open transaction, which never commits after an
                // error result. The scope and its context are discarded with this row.
                LogRowNotSaved(logger, caller.ShopId, exception.GetType().Name);
                return Errors.Inventory.RowRetryable;
            }
        }

        public Task<Error?> CheckWriteAsync(CancellationToken ct) =>
            access.CheckWriteAsync(caller.ActorUserId, caller.ShopId, caller.Session, _lease, ct);

        private async Task<ErrorOr<AddInventoryResultDto>> ReceiveAsync(CancellationToken ct)
        {
            var admission = await access.EnterAsync(caller.ActorUserId, caller.ShopId, caller.Session, ct);
            if (admission.IsError)
            {
                return admission.Errors;
            }

            _lease = admission.Value;

            // The row's own transaction (the executor's) carries the fence, so each row is authorized
            // against its own business date, not once per manifest.
            var shop = await services.GetRequiredService<IShopRepository>().GetByIdAsync(caller.ShopId, ct);
            if (shop is null)
            {
                return Errors.Shop.ShopNotFound;
            }

            var clock = services.GetRequiredService<IBusinessClock>();
            var postedAt = (row.PerformedAt ?? clock.UtcNow).ToUniversalTime();
            var fence = await services.GetRequiredService<IPostingPeriodPolicy>().AuthorizeForWriteAsync(
                caller.ShopId, clock.GetBusinessDate(postedAt, shop.BusinessTimeZoneId), ct);
            if (fence.IsError)
            {
                return fence.Errors;
            }

            var expiryLock = await services.GetRequiredService<IExpiryPolicyFence>().AcquireAsync(caller.ShopId, false, ct);
            if (expiryLock.IsError)
            {
                return expiryLock.Errors;
            }

            if (_lease.CurrentDecision().EnforcedDenial() is { } denied)
            {
                return denied;
            }

            var result = await writer.Processor.ProcessAsync(
                caller.ShopId,
                row,
                caller.ActorUserId,
                new ItemResolutionContext(),
                new InventoryUpdateContext(),
                ct);

            if (result.IsError)
            {
                return result.Errors;
            }

            if (await CheckWriteAsync(ct) is { } beforeSave)
            {
                return beforeSave;
            }

            await writer.UnitOfWork.SaveChangesAsync(ct);
            if (await CheckWriteAsync(ct) is { } beforeCommit)
            {
                return beforeCommit;
            }

            return result.Value.ToResultDto();
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Bulk intake row in shop {ShopId} was not saved and remains retryable ({ExceptionType}).")]
    private static partial void LogRowNotSaved(ILogger logger, Guid shopId, string exceptionType);
}
