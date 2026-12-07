using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Normalization;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Time;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Application.Features.GstReturns.Gstr3b;

public sealed class Gstr3bWriteScope(Gstr3bAccess access, IBusinessClock clock)
{
    internal FinancialOperationScope Create(
        Gstr3bActor actor, FinancialOperationType type, string operationKey, Gstr3bTarget target, Func<Error?> checkLease) =>
        new(actor.ShopId, type, operationKey)
        {
            SuspensionAction = LicenceAction.SourceCorrection,
            RecheckReplayAuthority = ct => RecheckAsync(actor, target, ct),
            RecheckBeforeCommit = async ct => await RecheckAsync(actor, target, ct) ?? checkLease(),
        };

    internal static ErrorOr<string> OperationKey(string? operationId)
    {
        var key = FinancialOperationHasher.NormalizeKey(operationId);
        return key is null || key.Length > OperationReceipt.MaxKeyLength || !StorableText.IsStorable(key)
            ? Errors.Operation.InvalidKey
            : key;
    }

    internal static bool CanStoreReason(string? reason) => StorableText.IsStorable(reason);

    internal static DateTimeOffset Timestamp(TimeProvider timeProvider)
    {
        // Return the same timestamp precision PostgreSQL stores with the adjustment.
        var now = timeProvider.GetUtcNow();
        return now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMicrosecond));
    }

    internal Error? SourceDenial(ShopLicenceLease lease, Gstr3bTarget target)
    {
        var key = target.Key;
        var end = clock.GetUtcWindow(key.PeriodStart, key.PeriodEnd, target.TimeZoneId).EndExclusive;
        return lease.CurrentDecision().ExistingSourceDenial(end);
    }

    private async Task<Error?> RecheckAsync(Gstr3bActor actor, Gstr3bTarget expected, CancellationToken ct)
    {
        if (await access.WriteDenialAsync(actor, ct) is { } denial)
        {
            return denial;
        }

        var period = new Gstr3bPeriod(expected.Key.PeriodStart, expected.Key.PeriodKind);
        var target = await access.ResolveTargetAsync(actor.ShopId, period, ct);
        if (target.IsError)
        {
            return target.FirstError;
        }

        return target.Value == expected ? null : Errors.Gstr3b.AdjustmentNotFound;
    }
}
