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
        if (funding is null
                || credit < 0
                || credit > funding.AmountPaise)
        {
            return false;
        }

        foreach (var (confirmation, amount) in funding.Allocations(credit))
        {
            {
                var statementRow = CreatePlanSwitchCreditAllocationRecordForRecordSwitchCredits(account, fulfilment, confirmation, amount);
                await using (var statementWrite = await db.CreateStatementWriteAsync(ct))
                {
                    statementWrite.Add(statementRow);
                    await statementWrite.SaveChangesAsync(ct);
                }
            }
        }

        return true;
    }
}
