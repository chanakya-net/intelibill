using Intelibill.Licensing.Application.Payments;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Payments;

internal sealed partial class PaymentStore
{
    private async Task<bool> RecordSwitchCreditsAsync(PaymentFulfilment fulfilment, long credit, CancellationToken ct)
    {
        var prior = fulfilment.Renewal!.PredecessorTermId;
        var account = fulfilment.AccountId;
        var funding = await PlanSwitchFunding.ReadAsync(db, account, prior, null, ct);
        if (funding is null || credit < 0 || credit > funding.AmountPaise)
            return false;
        foreach (var (confirmation, amount) in funding.Allocations(credit))
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO public.plan_switch_credit_allocations (account_id, order_id, confirmation_id, amount_paise)
                VALUES ({account}, {fulfilment.OrderId}, {confirmation}, {amount})
                """, ct);
        }
        return true;
    }
}
