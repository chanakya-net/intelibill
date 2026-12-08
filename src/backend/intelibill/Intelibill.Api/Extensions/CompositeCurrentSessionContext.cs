using Intelibill.Application.Common.Interfaces;
using Intelibill.Infrastructure.Data;

namespace Intelibill.Api.Extensions;

/// <summary>
/// Routes session reads to <see cref="HttpCurrentSessionContext"/> whenever an HTTP request is active,
/// and falls back to <see cref="IWorkerSessionScope"/> only in background worker DI scopes where
/// <see cref="IHttpContextAccessor.HttpContext"/> is null.
/// </summary>
internal sealed class CompositeCurrentSessionContext(
    HttpCurrentSessionContext httpSession,
    IWorkerSessionScope workerSession,
    IHttpContextAccessor httpContextAccessor) : ICurrentSessionContext
{
    public Guid? UserId => httpContextAccessor.HttpContext is not null
        ? httpSession.UserId
        : workerSession.UserId;

    public Guid? ActiveShopId => httpContextAccessor.HttpContext is not null
        ? httpSession.ActiveShopId
        : workerSession.ActiveShopId;
}
