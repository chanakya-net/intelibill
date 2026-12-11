using Microsoft.AspNetCore.Http;

namespace Intelibill.Infrastructure.Data;

/// <summary>
/// Single-use per-DI-scope session context for background workers executing shop-scoped work
/// without an <see cref="HttpContext"/>. Once entered, every EF statement and every inner
/// transaction (including REPEATABLE READ snapshots) receives both <c>app.current_user_id</c>
/// and <c>app.active_shop_id</c> via the standard tenant-context interceptors.
/// </summary>
internal interface IWorkerSessionScope
{
    Guid? UserId { get; }
    Guid? ActiveShopId { get; }
    bool IsEntered { get; }
    void Enter(Guid userId, Guid shopId);
}

internal sealed class WorkerSessionScope(IHttpContextAccessor httpContextAccessor) : IWorkerSessionScope
{
    public Guid? UserId { get; private set; }
    public Guid? ActiveShopId { get; private set; }
    public bool IsEntered { get; private set; }

    public void Enter(Guid userId, Guid shopId)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("User identifier must not be empty.", nameof(userId));
        }

        if (shopId == Guid.Empty)
        {
            throw new ArgumentException("Shop identifier must not be empty.", nameof(shopId));
        }

        if (httpContextAccessor.HttpContext is not null)
        {
            throw new InvalidOperationException(
                "Worker session scope cannot be entered while an HTTP request context is active.");
        }

        if (IsEntered)
        {
            throw new InvalidOperationException(
                "Worker session scope is single-use per DI scope and has already been entered.");
        }

        UserId = userId;
        ActiveShopId = shopId;
        IsEntered = true;
    }
}
