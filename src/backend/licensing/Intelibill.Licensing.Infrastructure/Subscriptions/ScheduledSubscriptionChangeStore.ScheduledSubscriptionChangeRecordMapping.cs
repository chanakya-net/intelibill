using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Application.Subscriptions;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Status;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Subscriptions;

internal sealed partial class ScheduledSubscriptionChangeStore
{

    private static ScheduledSubscriptionChangeRecord CreateScheduledSubscriptionChangeRecordForAppend(
        Guid change,
        TermFactsRow row,
        Int64 revision,
        DateTimeOffset at,
        CancellationSource source) =>
        new ScheduledSubscriptionChangeRecord
        {

            ChangeId = change,
            AccountId = row.AccountId,
            TermId = row.TermId,
            Revision = revision,
            Kind = CancellationReceipt.ScheduleKind,
            EffectiveAt = row.EndsAt,
            RecordedAt = at,
            PolicyVersion = SubscriptionCancellationsV1.Policy,
            ShopCount = source.Shops.Length,
            ShopHash = source.ShopHash,
        };
}
