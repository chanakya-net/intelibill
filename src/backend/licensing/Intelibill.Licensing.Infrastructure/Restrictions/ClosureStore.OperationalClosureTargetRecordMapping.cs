using Intelibill.Licensing.Application.Restrictions;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Infrastructure.Billing;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Infrastructure.Entitlements;
using Intelibill.Shared.Contracts.V1;
using Intelibill.Shared.Web.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace Intelibill.Licensing.Infrastructure.Restrictions;

internal sealed partial class ClosureStore
{

    private static OperationalClosureTargetRecord CreateOperationalClosureTargetRecordForPublishTarget(
        SavedClosure saved,
        ClosureTargetV1 target,
        ClosureValidatedTargetV1 consent,
        Guid publication) =>
        new OperationalClosureTargetRecord
        {

            ClosureId = saved.Id,
            AccountId = saved.AccountId,
            ShopId = target.ShopId,
            AffiliationRequestId = target.AffiliationRequestId,
            ShopName = target.ShopName,
            ConsentId = consent.ConsentId,
            WorkDigest = consent.WorkDigest,
            EventId = publication,
        };
}
