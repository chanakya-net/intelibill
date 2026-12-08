using System.Diagnostics;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;

namespace Intelibill.Api.Services.Audit;

internal sealed class HttpAuditContext(
    ICurrentSessionContext sessionContext,
    IHttpContextAccessor httpContextAccessor) : IAuditContext
{
    private const string ActiveShopRoleClaim = "active_shop_role";

    public AuditActorKind ActorKind =>
        httpContextAccessor.HttpContext is not null || sessionContext.UserId.HasValue
            ? AuditActorKind.User
            : AuditActorKind.System;

    public Guid? UserId => sessionContext.UserId;

    public Guid? ActiveShopId => sessionContext.ActiveShopId;

    public string? Role =>
        httpContextAccessor.HttpContext?.User.FindFirst(ActiveShopRoleClaim)?.Value;

    public string? DeviceId => null;

    public string? TraceId
    {
        get
        {
            var activity = Activity.Current;
            return activity is not null && activity.TraceId != default
                ? activity.TraceId.ToString()
                : null;
        }
    }

    public AuditActor ResolveActor(AuditActor? actorOverride = null) =>
        actorOverride ?? new AuditActor(ActorKind, UserId, Role, DeviceId);
}
