using ErrorOr;
using Intelibill.Licensing.Application.Audit;
using Intelibill.Licensing.Domain.Entities;

namespace Intelibill.Licensing.Application.AdminIdentities;

/// <summary>
/// A live Platform Owner's page of administrators and their capabilities, under the identity → session lock order;
/// the inspection, or its refusal, is audited.
/// </summary>
public sealed class ListAdminCapabilitiesQueryHandler(IAdminCapabilitiesStore store, ApplicationClock clock,
    AuditEvidenceFactory audit)
{
    private const int PageSize = 50;

    public Task<ErrorOr<AdminCapabilitiesPage>> Handle(ListAdminCapabilitiesQuery query, CancellationToken token)
    {
        var (caller, after) = query;
        return store.InTransactionAsync<AdminCapabilitiesPage>(async ct =>
        {
            var (actor, _) = await store.LockIdentitiesAsync(caller.AdminId, caller.AdminId, ct);
            var session = await store.LockSessionAsync(caller, ct);
            var now = clock.Time.GetUtcNow();
            if (AdminCapabilityAccess.CheckAuthority(caller, actor, session, now) is { } error)
            {
                return AdminCapabilityAccess.Deny(store, audit, caller, now, error);
            }

            var rows = await store.ListAsync(after, PageSize + 1, ct);
            var items = rows.Take(PageSize).Select(row => AdminCapabilityAccess.ToRow(row, caller.AdminId)).ToArray();
            store.Add(audit.Create(BootstrapAuditAction.AdminCapabilitiesInspected, now, AuditActor.Administrator,
                AuditReason.AdminCapabilitiesInspected, caller.AdminId));
            return new AdminCapabilitiesPage(items, rows.Count > PageSize ? items[^1].Id : null);
        }, token);
    }
}
