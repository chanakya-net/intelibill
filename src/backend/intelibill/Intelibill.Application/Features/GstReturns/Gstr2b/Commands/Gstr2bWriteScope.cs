using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Operations;
using Intelibill.Application.Common.Security;
using Intelibill.Application.Common.Time;
using Intelibill.Application.Features.GstReturns.Gstr2b.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Commands;

public sealed class Gstr2bWriteScope(Gstr2bAccess access, IBusinessClock clock)
{
    internal FinancialOperationScope Create(
        Gstr2bActor actor,
        FinancialOperationType type,
        string key,
        Gstr2bShop shop,
        Func<Error?> checkLease) =>
        new(actor.ShopId, type, key)
        {
            SuspensionAction = LicenceAction.SourceCorrection,
            RecheckReplayAuthority = ct => RecheckAsync(actor, shop, ct),
            RecheckBeforeCommit = async ct => await RecheckAsync(actor, shop, ct) ?? checkLease(),
        };

    internal Task<Error?> CheckActorAsync(Gstr2bActor actor, CancellationToken ct) =>
        access.CheckActorAsync(actor.ShopId, actor.UserId, actor.Session, ct);

    internal static ErrorOr<string> OperationKey(string? raw)
    {
        var key = FinancialOperationHasher.NormalizeKey(raw);
        return key is null || key.Length > OperationReceipt.MaxKeyLength ? Errors.Operation.InvalidKey : key;
    }

    internal Error? CheckSource(ShopLicenceLease lease, Gstr2bShop shop, GstReturnMonth month, DateTimeOffset now)
    {
        var day = clock.GetBusinessDate(now, shop.TimeZoneId);
        if (month.LastDay >= day)
        {
            return Errors.Gstr2b.ReportingMonthOpen;
        }

        var end = clock.GetUtcWindow(month.FirstDay, month.LastDay, shop.TimeZoneId).EndExclusive;
        return lease.CurrentDecision().ExistingSourceDenial(end);
    }

    private async Task<Error?> RecheckAsync(Gstr2bActor actor, Gstr2bShop expected, CancellationToken ct)
    {
        if (await CheckActorAsync(actor, ct) is { } denied)
        {
            return denied;
        }

        var current = await access.ReadShopAsync(actor.ShopId, ct);
        if (current.IsError)
        {
            return current.FirstError;
        }

        return current.Value.Gstin == expected.Gstin ? null : Errors.Gstr2b.ShopNotRegistered;
    }
}

public sealed record Gstr2bActor(Guid ShopId, Guid UserId, SessionClaims? Session);
