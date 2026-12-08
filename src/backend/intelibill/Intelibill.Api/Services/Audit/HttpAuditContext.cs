using System.Diagnostics;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Interfaces;

namespace Intelibill.Api.Services.Audit;

internal sealed class HttpAuditContext(
    ICurrentSessionContext sessionContext,
    IHttpContextAccessor httpContextAccessor,
    AuditActorScope? actorScope = null) : IAuditContext
{
    private const string ActiveShopRoleClaim = "active_shop_role";
    private const string LicensingServiceActorName = "licensing";
    private static readonly PathString InternalPathPrefix = new("/internal");

    public AuditActorKind ActorKind => ResolveBaseActor().Kind;

    public Guid? UserId => ResolveBaseActor().UserId;

    public Guid? ActiveShopId => sessionContext.ActiveShopId;

    public string? Role => ResolveBaseActor().Role;

    public string? DeviceId => ResolveBaseActor().DeviceId;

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
        actorOverride ?? ResolveBaseActor();

    private AuditActor ResolveBaseActor()
    {
        if (actorScope?.CurrentActor is { } scopedActor)
        {
            return scopedActor;
        }

        var httpContext = httpContextAccessor.HttpContext;
        if (httpContext is not null
            && httpContext.Request.Path.StartsWithSegments(InternalPathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return new AuditActor(AuditActorKind.Service, null, LicensingServiceActorName, null);
        }

        if (httpContext is not null || sessionContext.UserId.HasValue)
        {
            var role = httpContext?.User.FindFirst(ActiveShopRoleClaim)?.Value;
            return new AuditActor(AuditActorKind.User, sessionContext.UserId, role, null);
        }

        return new AuditActor(AuditActorKind.System, null, null, null);
    }
}
