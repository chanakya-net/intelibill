using ErrorOr;

namespace Intelibill.Licensing.Application.Catalogue;

/// <summary>Lists plans with their open drafts, a page at a time.</summary>
public sealed class ListPlanDraftsQueryHandler(ICatalogueDraftStore store, ApplicationClock clock)
{
    private const int PageSize = 50;

    public Task<ErrorOr<PlanPage>> Handle(ListPlanDraftsQuery query, CancellationToken token)
    {
        var (caller, after) = query;
        return store.InTransactionAsync<PlanPage>(async ct =>
        {
            if (await CatalogueAuthority.EnterAsync(store, caller, clock.Time, ct) is { } denied)
            {
                return denied;
            }

            var rows = await store.ListPlanDraftsAsync(after, PageSize + 1, ct);
            var items = rows.Take(PageSize).Select(row => CatalogueDraftViews.ToItem(row.Plan, row.Draft)).ToArray();
            return new PlanPage(items, rows.Count > PageSize ? items[^1].PlanId : null);
        }, token);
    }
}
